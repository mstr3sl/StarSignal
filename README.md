# StarSignal 2.0

A Windows dashboard for Discord Rich Presence. Edit an activity, save presets, and choose Stable, PTB or Canary. The animated mascot in the editor is local. Discord shows the art associated with your application asset key.

## Get started

- **Portable** — Extract the portable ZIP into a writable folder. Keep StarSignal.exe and portable.flag together. Move the adjacent Data folder with the app to keep presets.
- **Installed** — Quit an older copy from the tray, run StarSignalSetup.exe and choose Install / update. Launch StarSignal from Start. Settings are in %LOCALAPPDATA%\StarSignal\Data. Uninstall through Windows Installed Apps or run setup again. Presets are retained. The installed setup executable can remain after it uninstalls itself.

Open your chosen Discord desktop client and sign in. Copy the Application ID from your [Discord application](https://discord.com/developers/applications). Enter it in StarSignal and choose **Apply presence**. The connection card shows the Discord username. Enable activity sharing in Discord to let friends see the result.

## Editing

**My presets** opens your library. Type a name and choose **Save draft**. Select a saved name to load or duplicate it. Edit the selected name before choosing **Rename**. Import opens an external JSON preset in the editor. Save it to add it to your library. Previous StarSignal JSON presets still work. Review imported links before applying.

Use the timer menu to select Off, Elapsed or Countdown. Enter hours, minutes and seconds, up to seven days. Elapsed starts with the entered offset. Countdown clears the activity at zero. **Restart timer** publishes the current draft with a new start or end time. Reapplying the same timer settings on the same app and channel keeps the original timestamp.

## Background operation

Closing the window hides it by default. Double-click the tray star to reopen. Right-click to clear the activity or quit. Disable **Close to tray** in Settings to make X quit. Each user session runs a single copy. Quit the active copy before switching between installed and portable builds.

Enable **Start at sign-in** and **Restore activity at sign-in** to republish the last accepted activity. An older build's settings load as a draft until you apply them. Reconnects preserve the original timestamp. An expired countdown stays cleared. **Clear presence** cancels restoration until you apply again. Quit closes the session while retaining your sign-in preference. If the Discord account changes during an automatic reconnect, apply manually to confirm the new account.

## Build

Run ./build.ps1 from PowerShell on 64-bit Windows with .NET Framework 4.8. It builds the multi-size icon from Star.xaml and compiles both Windows executables. Include portable.flag in portable distributions. The installer embeds its own copy of the app.
