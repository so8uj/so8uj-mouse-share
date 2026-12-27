# Security

## Privacy

Mouse Share has no accounts, ads, analytics or update checks. It connects only between your own PCs on your local network. It does not send data to the author or anyone else.

On the Main PC it reads keyboard and mouse input so it can forward it, only while you are controlling another PC. Keystrokes are never written to disk. The activity log records connection messages only.

## What it can change on your PC

Each of these happens only when you ask for it:

| You choose             | Change                                                    |
| ---------------------- | --------------------------------------------------------- |
| Start with Windows     | One entry under `HKCU\...\CurrentVersion\Run`              |
| Control this PC        | Windows Mouse Keys is on while controlled, then restored   |
| Allow / Block          | A Windows Firewall rule for this exe                      |
| Work on lock screen    | A Windows service and a copy of the exe in Program Files  |

Settings are stored in `%APPDATA%\so8uj\MouseShare`, with the password encrypted by Windows.

## Check your download

Compare the result with `SHA256SUMS.txt` in the same release:

```powershell
Get-FileHash .\so8ujMouseShare.exe -Algorithm SHA256
```

With the GitHub CLI you can also confirm the file was built from this repository:

```
gh attestation verify so8ujMouseShare.exe --repo so8uj/so8uj-mouse-share
```

## Reporting a vulnerability

Please do not open a public issue. Use **Security > Report a vulnerability** on the GitHub repository.
