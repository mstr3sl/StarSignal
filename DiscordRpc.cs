using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

internal sealed class DiscordRpc : IDisposable
{
    private readonly NamedPipeClientStream pipe;
    private readonly SemaphoreSlim writeLock = new SemaphoreSlim(1, 1);
    private readonly TaskCompletionSource<string> ready = new TaskCompletionSource<string>();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> replies =
        new ConcurrentDictionary<string, TaskCompletionSource<bool>>();
    private static readonly string[] Channels = { "Discord", "DiscordPTB", "DiscordCanary" };
    public readonly string ApplicationId;
    public readonly int Channel;
    public string UserId { get; private set; }
    public string Username { get; private set; }
    public Task Closed { get; private set; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    // Open the existing pipe for overlapped I/O and permit identity checks only.
    private static SafePipeHandle OpenPipe(int index)
    {
        const uint readWrite = 0xC0000000;
        const uint openExisting = 3;
        const uint overlapped = 0x40000000;
        const uint identifyOnly = 0x00110000;
        return CreateFile(@"\\.\pipe\discord-ipc-" + index, readWrite, 0, IntPtr.Zero,
            openExisting, overlapped | identifyOnly, IntPtr.Zero);
    }

    private DiscordRpc(NamedPipeClientStream pipe, int channel, string applicationId)
    {
        this.pipe = pipe;
        Channel = channel;
        ApplicationId = applicationId;
        Closed = ReceiveLoop();
    }

    public static async Task<DiscordRpc> Connect(int channel, string applicationId)
    {
        bool accessDenied = false;
        for (int index = 0; index < 10; index++)
        {
            var handle = OpenPipe(index);
            if (handle.IsInvalid)
            {
                accessDenied |= Marshal.GetLastWin32Error() == 5;
                handle.Dispose();
                continue;
            }

            NamedPipeClientStream candidate = null;
            bool ownsPipe = false;
            try
            {
                candidate = new NamedPipeClientStream(PipeDirection.InOut, true, true, handle);
                if (!MatchesChannel(candidate, channel))
                    continue;

                var rpc = new DiscordRpc(candidate, channel, applicationId);
                ownsPipe = true;
                try
                {
                    await rpc.Send(0, new { v = 1, client_id = applicationId }).ConfigureAwait(false);
                    rpc.Username = await Within(rpc.ready.Task).ConfigureAwait(false);
                    return rpc;
                }
                catch
                {
                    rpc.Dispose();
                    throw;
                }
            }
            finally
            {
                if (candidate == null) handle.Dispose();
                else if (!ownsPipe) candidate.Dispose();
            }
        }
        if (accessDenied)
            throw new IOException("Some Discord connections were inaccessible. Open the selected client in your Windows session and launch both apps normally.");
        throw new IOException("Open and sign in to the selected Discord desktop client, then try again.");
    }

    private static bool MatchesChannel(NamedPipeClientStream candidate, int channel)
    {
        uint pid;
        if (!GetNamedPipeServerProcessId(candidate.SafePipeHandle, out pid)) return false;
        try
        {
            using (var process = Process.GetProcessById((int)pid))
                return string.Equals(process.ProcessName, Channels[channel], StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    public async Task SetActivity(object activity)
    {
        string nonce = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<bool>();
        replies.TryAdd(nonce, completion);
        try
        {
            await Send(1, new { cmd = "SET_ACTIVITY", args = new { pid = Process.GetCurrentProcess().Id, activity = activity }, nonce = nonce }).ConfigureAwait(false);
            await Within(completion.Task).ConfigureAwait(false);
        }
        finally
        {
            TaskCompletionSource<bool> ignored;
            replies.TryRemove(nonce, out ignored);
        }
    }

    private static async Task<T> Within<T>(Task<T> task)
    {
        if (await Task.WhenAny(task, Task.Delay(4500)).ConfigureAwait(false) != task)
            throw new TimeoutException("Discord did not acknowledge the request. Try again.");
        return await task.ConfigureAwait(false);
    }

    private Task Send(int opcode, object payload)
    {
        return WriteFrame(opcode, Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(payload)));
    }

    private async Task WriteFrame(int opcode, byte[] body)
    {
        byte[] frame = new byte[8 + body.Length];
        Buffer.BlockCopy(BitConverter.GetBytes(opcode), 0, frame, 0, 4);
        Buffer.BlockCopy(BitConverter.GetBytes(body.Length), 0, frame, 4, 4);
        Buffer.BlockCopy(body, 0, frame, 8, body.Length);
        await writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            Task write = pipe.WriteAsync(frame, 0, frame.Length);
            if (await Task.WhenAny(write, Task.Delay(4500)).ConfigureAwait(false) != write)
            {
                Dispose();
                throw new TimeoutException("The Discord connection stopped responding.");
            }
            await write.ConfigureAwait(false);
        }
        finally { writeLock.Release(); }
    }

    private async Task ReceiveLoop()
    {
        try
        {
            byte[] header = new byte[8];
            var serializer = new JavaScriptSerializer();
            while (true)
            {
                await ReadFully(header).ConfigureAwait(false);
                int opcode = BitConverter.ToInt32(header, 0);
                int length = BitConverter.ToInt32(header, 4);
                if (length < 0 || length > 1024 * 1024) throw new IOException("Invalid Discord frame.");
                byte[] body = new byte[length];
                await ReadFully(body).ConfigureAwait(false);

                if (opcode == 3)
                {
                    await WriteFrame(4, body).ConfigureAwait(false);
                    continue;
                }
                if (opcode != 1 && opcode != 2) continue;
                var message = serializer.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(body));
                var data = Value(message, "data") as Dictionary<string, object>;
                var reason = Value(data, "message") as string ?? Value(message, "message") as string;
                if (opcode == 2)
                {
                    if (Convert.ToInt32(Value(message, "code")) == 4000)
                        throw new InvalidDataException(reason ?? "Invalid application ID.");
                    throw new IOException(reason ?? "Discord closed the connection.");
                }

                string evt = Value(message, "evt") as string;
                if (evt == "READY")
                {
                    var user = Value(data, "user") as Dictionary<string, object>;
                    UserId = Value(user, "id") as string;
                    ready.TrySetResult(Value(user, "username") as string ?? "(unknown user)");
                    continue;
                }

                string nonce = Value(message, "nonce") as string;
                TaskCompletionSource<bool> call;
                if (nonce != null && replies.TryRemove(nonce, out call))
                {
                    if (evt == "ERROR") call.TrySetException(new InvalidDataException(reason ?? "Discord rejected the activity."));
                    else if ((Value(message, "cmd") as string) == "SET_ACTIVITY") call.TrySetResult(true);
                    else call.TrySetException(new IOException("Unexpected response from Discord."));
                }
                else if (evt == "ERROR" && !ready.Task.IsCompleted)
                    ready.TrySetException(new InvalidDataException(reason ?? "Discord rejected the Application ID."));
            }
        }
        catch (Exception error)
        {
            Dispose();
            ready.TrySetException(error);
            foreach (var pending in replies)
                pending.Value.TrySetException(error);
        }
    }

    private async Task ReadFully(byte[] bytes)
    {
        for (int offset = 0; offset < bytes.Length;)
        {
            int count = await pipe.ReadAsync(bytes, offset, bytes.Length - offset).ConfigureAwait(false);
            if (count == 0) throw new EndOfStreamException("Discord disconnected.");
            offset += count;
        }
    }

    private static object Value(Dictionary<string, object> data, string key)
    {
        object value;
        return data != null && data.TryGetValue(key, out value) ? value : null;
    }

    public void Dispose() { pipe.Dispose(); }
}



