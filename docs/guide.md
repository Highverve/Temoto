# Temoto guide

## Controls

- **Shift, Ctrl, Alt:** tap for the next key, double-tap to lock, or hold while pressing others. Win: tap, then a key; tap twice for the Start menu.
- **Hold a letter** for its corner symbol and accents; slide to choose.
- **Slide on the space bar** to move the caret (with Shift to select, with Ctrl by words).
- **Hold Backspace** and slide left to strike out words; let go to delete them, or slide back first to keep them. Slide up before letting go to highlight them instead, for Copy, Cut or Paste. Past the middle it runs on by itself. Words from before what you typed here show as grey blocks. Settings > Keyboard turns this off, and then holding repeats. Terminals and some games don't select text this way.
- **Trackpad:** tap to click, two fingers to right-click or scroll, three to middle-click; tap, then hold and move to drag.
- **PC's screen on the pad:** the eye at the bottom shows the PC's screen around its mouse, and the bar above it zooms. The view glides after the mouse; Settings > Mouse has how smoothly, or turns that off. It is sent only while it's showing, over the same encrypted connection, and never kept. To rule it out, turn off "Let paired phones see the screen around the mouse" on the PC.
- **Scroll wheel:** touch or drag the dot off the middle and hold; it scrolls steadily, faster the farther out. Let go to stop. Lying down, left is up and right is down.
- **Layout:** drag a handle to move the keyboard, pad, buttons or scroll wheel. The buttons and wheel also fit beside the keyboard or pad in portrait, and above or below them in landscape. Each way up is remembered separately.
- **Typed text:** the bar above the keys shows what you typed and the last shortcut; it is never saved. Tap in it, or slide along it, to move the caret on the PC. The bin clears it, with a second tap to confirm.
- **Look:** the theme sets the colors, and any animated background takes them on. The transparency slider sets how much of it shows through the keys and buttons.
- **Settings > About** shows the last crash, if any, and why Android last ended the app.
- **Fn** has F1 to F12, Home, End, Page Up and Down, Delete and the media keys.

Windows doesn't let the phone control windows running as administrator unless Temoto runs as administrator too, and never UAC prompts or the lock screen.

## Projects

| Project | What it is |
| --- | --- |
| `src/Temoto.Protocol` | Messages, pairing code, certificates and discovery, shared by both sides |
| `src/Temoto.Host` | The PC app: server, pairing question, `SendInput`, pictures of the screen |
| `src/Temoto.Client` | The phone app's UI and connection, without anything Android |
| `src/Temoto.Android` | The Android shell: tilt sensor, full screen, haptics |
| `src/Temoto.Desktop` | The phone app in a window, to work on it. F8 turns it |
| `tests/Temoto.Tests` | Set `TEMOTO_SHOTS` to a folder for screenshots of the UI |

`package.cmd` builds both apps into `dist`. Android builds are signed with `src/Temoto.Android/signing/temoto.keystore`, which is git-ignored: keep a copy, as an APK signed with another key won't install over this one.

## How it works

- **Rotation:** the Android window stays in portrait. The deck draws every key and button itself and moves each to its place for the new angle (`Deck/Turn.cs`, `Deck/DeckControl.cs`).
- **Security:** mutual TLS with self-signed certificates. Each side trusts only the certificate it paired with. The digits cover both certificates, and the phone commits to its random number before seeing the PC's, so someone in between can't make them match.
- **Ports:** TCP 47821 for the connection, UDP 47820 for finding PCs.
- **Letting go:** the PC releases every held key and button when a phone disconnects or is silent for six seconds.
