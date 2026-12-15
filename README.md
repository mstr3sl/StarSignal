# StarSignal

A Windows desktop studio for Discord Rich Presence. Select Stable, PTB or Canary, enter your Discord application ID, edit the preview, then choose **Apply presence**. A successful connection shows the Discord username.

## Portable
Extract the complete ZIP to a writable folder. Run StarSignal.exe alongside portable.flag. Settings and named JSON presets live in the adjacent Data folder. Move that folder with the executable to carry your profiles. On first use the app reads existing Presence Studio settings when available.

## Install
Run StarSignalSetup.exe and choose Install / update. This installs the studio in your user account and adds a Start menu shortcut. Select the sign-in checkbox to launch in the system tray at login and restore your last applied activity when Discord becomes available. Minimize to keep the app running. Double-click its tray icon to reopen it. Clear presence stops automatic restoration for the session. Close the studio before updating or uninstalling. Run setup again to uninstall. Installed settings and presets live in %LOCALAPPDATA%\StarSignal\Data. Use Load preset to import a portable preset into the editor, then Save preset to keep a local copy.

## Edit
Save preset writes a named JSON file. Load preset opens it as a draft. Apply publishes the draft. The minutes field sets elapsed time already on the clock, or time remaining when Countdown is selected. Reapplying the same timing options preserves the running clock. Clear and apply again to restart it. The VPN preset includes example addresses. Button links use HTTPS. Upload artwork to your Discord application's Rich Presence assets and enter its key in the editor.

## Build
Run build.ps1 in Windows PowerShell from a 64-bit Windows installation with .NET Framework 4.8. The build produces the dashboard executable and a standalone installer.
