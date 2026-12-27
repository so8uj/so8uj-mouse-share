<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="assets/logo-white.png">
    <img src="assets/logo.png" alt="SO8UJ" width="360">
  </picture>
</p>

<h1 align="center">Mouse Share</h1>

<p align="center">
  One keyboard and mouse for up to 4 Windows PCs over Wi-Fi, like using multiple monitors.<br>
  Free and open source.
</p>

<p align="center">
  <a href="https://github.com/so8uj/so8uj-mouse-share/releases/latest/download/so8ujMouseShare.exe"><b>Download</b></a> &middot;
  <a href="https://mouse-control.so8uj.com/">Website</a>
</p>

<p align="center"><img src="assets/screenshot.png" alt="The Mouse Share window" width="520"></p>

## Use it

1. Copy `so8ujMouseShare.exe` to every PC and open it. There is nothing to install.
2. On the PC with the keyboard and mouse, choose **Main PC** and press **Start**. Allow it in Windows Firewall.
3. On each other PC, choose **Other PC**, type the Main PC's password and press **Start**.
4. On the Main PC, drag the screens to arrange them left to right.
5. Push the mouse past a screen edge to move to the next PC.

**Ctrl+Alt+Home** brings control back to the Main PC.

## Features

- Mouse, buttons, wheel and keyboard sharing
- Text clipboard follows the mouse
- Shows the pointer on PCs that have no mouse plugged in (draws it if Windows will not; also switches on Mouse Keys while controlled, so with Num Lock off the number pad moves the pointer)
- Finds the Main PC automatically (or type its IP)
- Encrypted and password protected (AES-256 + HMAC-SHA256)
- Firewall status with Allow and Block buttons
- Runs in the system tray and reconnects by itself
- Activity log in `%APPDATA%\so8uj\MouseShare\log.txt`

## Start with Windows and the lock screen

- **Start with Windows** opens the app after you sign in and starts sharing.
- **Work on lock screen** (Other PC only, needs administrator) installs a Windows service, so you can also type on that PC's lock and sign-in screens. It installs to `Program Files\so8uj Mouse Share`. Untick it to remove it.

## Limits

- Windows 10 and 11 only.
- To control apps running as administrator, run Mouse Share as administrator on that PC.
- Ctrl+Alt+Del and Win+L cannot be sent from the Main PC.
- Screens are arranged left and right only. Files cannot be dragged between PCs.
- The exe is not code-signed yet, so Windows may warn about an unknown publisher.

## Is it safe?

Yes, and you can check: all the source is here, releases are built by GitHub from that source, and each has a SHA-256 checksum. See [SECURITY.md](SECURITY.md) for privacy details and how to verify a download.

If Windows shows **Windows protected your PC**, that means the file is unsigned and new. Download it only from this repository, then choose **More info** and **Run anyway**.

## Network

The Main PC listens on TCP 24821 and UDP 24822. All PCs must be on the same network, and guest Wi-Fi often blocks PC-to-PC traffic.

## Build

No SDK is needed. The C# compiler included in Windows builds everything.

```bat
build.bat          :: bin\so8ujMouseShare.exe
build.bat test     :: build and run the tests
build.bat assets   :: redraw the app icon from the logo
```

| Folder   | Contents                                            |
| -------- | --------------------------------------------------- |
| `src`    | The application                                     |
| `tests`  | Main and client talking over localhost              |
| `tools`  | App icon generator                                  |
| `assets` | Logo, icon and screenshot                           |

See [CONTRIBUTING.md](CONTRIBUTING.md) if you want to help.

## Author

**Sobuj** (so8uj): [so8uj.com](https://so8uj.com) &middot; [GitHub](https://github.com/so8uj) &middot; [Facebook](https://facebook.com/so8uj)

## License

The code is [MIT licensed](LICENSE). The SO8UJ name and logo belong to the author; please use your own in modified versions.
