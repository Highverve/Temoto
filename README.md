<img src="design/icons/6g-enso-key.svg" width="96" alt="">

# Temoto

Use an Android phone as the keyboard and mouse of a Windows PC on the same Wi-Fi. *Temoto* (手元) is Japanese for "at hand".

- A full keyboard with PC keys, a trackpad, mouse buttons and a scroll wheel
- The PC's screen around the mouse, live on the trackpad
- The PC's open apps, to switch between them
- A keyboard that splits in two for your thumbs in landscape, or goes round them in circles
- The PC's clipboard history (Win+V), to paste from or copy to the phone
- Your own shortcut buttons, for keys or saved texts, with an icon each
- The PC's volume, and mute for its sound and microphone
- A number pad
- Drag them into the layout you like, in profiles to switch between, with separate ones for portrait and landscape
- Themes, accent colors and animated backgrounds, light or dark
- Encrypted, and only for phones you've paired by comparing a six-digit code

## Getting started

1. Run `Temoto.exe` on the PC and allow it through Windows Firewall on **private** networks.
2. Install `Temoto.apk` on the phone, open it and choose the PC.
3. Check that both show the same code, and choose **Codes match** on both.

## Building

Run `package.cmd`. It needs the .NET 10 SDK with the Android workload, and the Android SDK, and puts both apps in `dist`.

The [guide](docs/guide.md) covers every control, the projects and how it works.

## License

[MIT](LICENSE). The shortcuts' icons are Google's [Material Icons](https://github.com/google/material-design-icons), under the [Apache License 2.0](src/Temoto.Client/Assets/material-icons.LICENSE.txt).
