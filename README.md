<p align="center">
  <img src="Assets/icon.png" width="128" alt="C64U Slim-Viewer logo">
</p>

<h1 align="center">C64U Slim-Viewer</h1>

<p align="center">
  <a href="https://github.com/gruetze-software/C64UViewer/releases/latest"><img src="https://img.shields.io/github/v/release/gruetze-software/C64UViewer" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20macOS-blue" alt="Windows, Linux, and macOS">
  <a href="https://dotnet.microsoft.com/download/dotnet/10.0"><img src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet" alt=".NET 10"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-green" alt="MIT license"></a>
</p>

Watch live VIC video and listen to audio from your Commodore 64 Ultimate or Ultimate 64 over your local network. C64U Slim-Viewer runs on Windows, Linux, and Apple Silicon and Intel Macs. It is built with .NET 10 and Avalonia.

<img width="782" height="604" alt="grafik" src="https://github.com/user-attachments/assets/f78c3860-4bb6-49fb-8ddc-1090567e6a0c" />

<img width="342" height="401" alt="grafik" src="https://github.com/user-attachments/assets/08d152b1-b452-4e29-9af5-f55552995eee" />


## Features

- **Live video and optional audio.** The viewer can receive both streams simultaneously on separate UDP ports. You start the streams on the C64U.
- **Adjustable CRT effects.** Turn scanlines and screen glow on independently and set their strength in the **CRT** dialog. **Apply** saves your settings.
- **Native Wayland on Linux.** The viewer tries Wayland first and falls back to X11. Set `C64UVIEWER_LINUX_BACKEND=x11` or `C64UVIEWER_LINUX_BACKEND=wayland` to select a backend explicitly.
- **Release notifications.** The viewer checks GitHub for updates.

## Installation

Download the package for your platform from [GitHub Releases](https://github.com/gruetze-software/C64UViewer/releases).

<a href="https://snapcraft.io/c64uviewer"><img src="https://snapcraft.io/static/images/badges/en/snap-store-black.svg" alt="Get it from the Snap Store" width="160"></a>

| Platform | Installation |
| --- | --- |
| Windows x64 | Extract the ZIP and run `c64uviewer.exe`. Keep the included `SDL2.dll` next to the EXE for audio. |
| Debian, Ubuntu or Linux Mint (x86-64) | Install the DEB with `sudo apt install ./c64uviewer_VERSION_amd64.deb`. Replace `VERSION` with the version in the downloaded filename. |
| macOS | Download the signed DMG for Apple Silicon (`arm64`) or Intel (`x64`), open it and drag `C64UViewer.app` into Applications. SDL2 is included. |

The release packages include the .NET runtime.

## Set up video and audio

Connect the C64U and the computer running the viewer to the same local network. Use wired Ethernet on the C64U for streaming. The viewer displays the destination address next to **PC IP**.

On the C64U, open **WiFi Network Setup** and set Wi-Fi to **Disabled**. Check that **Wired Network Setup** shows an IPv4 address.

| Stream | Default destination port | Viewer setting |
| --- | --- | --- |
| VIC video | UDP `11000` | **Video Port** |
| Audio | UDP `11001` | Enable **Audio** and check **Port** next to it |

1. On the C64U, open **Data Streams** in the configuration menu. Set **Stream VIC to** to the viewer's IP address and video port, for example `192.168.178.50:11000`.
2. For sound, set the audio stream destination to the same IP address and the audio port, for example `192.168.178.50:11001`.
3. Open the C64U's **Streams** menu and start the **VIC** stream. Start the **Audio** stream there as well if you want sound. Menu labels and shortcuts can vary by firmware.
4. With both streams active, the viewer shows **STREAMING ACTIVE (VIDEO + AUDIO)**. Play a game or demo with sound to check audio output.

### Start streams from the viewer (REST API)

Instead of using the C64U menu, you can start and stop the streams from the viewer. Enter the C64U's IP address next to **C64U** and select **Start**. The viewer asks the C64U to send video, and audio if **Audio** is enabled, to this PC's IP address and ports. **Stop** stops both streams.

Firmware 3.12 and later can protect the network services with a **Network Password**. If you set one on the C64U, enter the same password next to **Password**. The viewer sends it in the `X-Password` header. If the password is missing or wrong, the C64U answers with `403 Forbidden` and the viewer shows an error in the status bar. Leave the field empty if no password is set. The address and password are saved in plain text in `settings.json`.

The C64U sends the streams only through its wired Ethernet port, even when the REST request reaches it over Wi-Fi. If Wi-Fi and Ethernet are both enabled on the C64U, it may fail to find this PC and answer **Start** with `404 Network Host Resolve Error`; the viewer then shows a hint in the status bar. Disable Wi-Fi on the C64U (**WiFi Network Setup** → **Disabled**), enter the C64U's wired IP address next to **C64U**, and select **Start** again.

If the C64U shows **“Cannot find MAC of specified host.”**, disable Wi-Fi on the C64U, check its Ethernet connection, and try again with the viewer computer's LAN address as the destination.

If video works and audio is silent, check that the **Audio** stream is running on the C64U and that its destination matches the viewer's audio port. If a firewall blocks incoming traffic, allow the viewer on your private network in Windows or allow the relevant UDP ports. With UFW, for example:

```sh
sudo ufw allow 11000/udp
sudo ufw allow 11001/udp
```

### Color palette

When you select **Start**, or when a stream that is already running appears, the viewer looks for the C64U's own colors. This needs the C64U address, and the password if one is set. It uses the first way that works, and the status bar shows which one it was:

1. **Video stream (firmware 3.16 and later).** The C64U sends its active palette with the video. Palette changes show up in the viewer automatically.
2. **Ultimate Command Interface, shown as "UCI" (firmware 3.15).** The viewer reads the active palette once, before the stream starts. **Command Interface** must be enabled on the C64U. The C64 pauses for about a second, and the picture of a running program can flicker meanwhile. Avoid it while the C64 is loading from disk. A program can hide the interface or keep it busy, so the viewer tries for up to 8 seconds. If that fails, the status bar shows "UCI failed" and the colors may differ from the C64U; select **Start** again.
3. **FTP.** The viewer downloads the configured palette file from the C64U. **FTP File Service** must be enabled. If no palette is configured, the viewer uses the firmware's default colors.
4. **Your own file.** If nothing else works, load a palette file as described below.

Streams started in the C64U menu do not include the palette, so step 1 does not apply to them.

To choose a palette yourself, open **CRT**, select **Load .vpl...** and then **Apply**. The file overrides the C64U's palette until you select **Automatic** and **Apply**.

A program on the C64 can change the colors while it runs, and **Apply Palette** in the C64U menu changes them without saving. Firmware before 3.16 does not report such changes. To pick them up with firmware 3.15, select **Start** again, or open **CRT** and select **Read active palette from C64U**; the new colors are used right away. The C64 pauses for about a second each time.

### CRT effects

Open **CRT** while video is running. **Scanlines** add dark horizontal lines. **Screen glow** softens bright edges. Set the strength for each effect and select **Apply** to save your choices for the next launch.

## Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), then run:

```sh
git clone https://github.com/gruetze-software/C64UViewer.git
cd C64UViewer
dotnet build -c Release
```

## Credits and license

Developed by **Grütze-Software** and released under the [MIT License](LICENSE). Thanks to Gideon's Logic for the Ultimate 64 hardware and to [Perifractic (Retro Recipes)](https://www.youtube.com/@RetroRecipes) for inspiring projects that bring the C64 into the modern era.

[![Support development on Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20development-FF5E5B?logo=kofi&logoColor=white)](https://ko-fi.com/gruetzesoftware)
