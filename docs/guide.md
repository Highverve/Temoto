# Temoto guide

## Controls

- **Shift, Ctrl, Alt:** tap for the next key, double-tap to lock, or hold while pressing others. Win: tap, then a key; tap twice for the Start menu.
- **Hold a letter** for its corner symbol and accents; slide to choose.
- **Slide on the space bar** to move the caret (with Shift to select, with Ctrl by words).
- **Hold Backspace** and slide left to strike out words; let go to delete them, or slide back first to keep them. Slide up before letting go to highlight them instead, for Copy, Cut or Paste. Past the middle it runs on by itself. Words from before what you typed here show as grey blocks. Settings > Keyboard turns this off, and then holding repeats. Terminals and some games don't select text this way.
- **Trackpad:** tap to click, two fingers to right-click or scroll, three to middle-click; tap, then hold and move to drag.
- **PC's screen on the pad:** the eye at the bottom shows the PC's screen around its mouse, and the bar above it zooms. The view glides after the mouse; Settings > Mouse has how smoothly, or turns that off. It is sent only while it's showing, over the same encrypted connection, and never kept. To rule it out, turn off "Let paired phones see the screen around the mouse" on the PC.
- **Scroll wheel:** touch or drag the dot off the middle and hold; it scrolls steadily, faster the farther out. Let go to stop. Lying down, left is up and right is down.
- **Profiles:** each keeps a whole layout, for portrait and landscape: where things are, which are shown, their sizes, the number row and the typed text. Tap the button right of the settings to add, name, reorder or delete them. Hold it and slide left or right to switch without leaving the main screen. Changes to the layout go into the profile in use.
- **Adding and removing:** hold the swap button at the bottom right, or choose "Add, remove or move containers" on the profiles page. Then × takes a container out, the tiles at the bottom put one in, and any part of one drags it, which is the only time they move. Portrait and landscape have their own.
- **Apps:** the PC's open apps, as on its taskbar, once added to a layout. Tap one to switch to it, and again for its next window, or to minimize it if it has just the one. Hold it for a list of its windows, and slide to one; the one in front is minimized. It is sent only while it's showing. To rule it out, turn off "Let paired phones see and switch between open apps" on the PC.
- **Layout:** the buttons and wheel also fit beside the keyboard or pad in portrait, and above or below them in landscape. Each way up is remembered separately.
- **Split keyboard:** Settings > Layout > Landscape has a switch to put half the keys under each thumb, with the pad and everything else between. Each half and the text bar can be moved by itself, and this arrangement is kept apart from the one for a whole keyboard. The size slider sets how wide the halves are.
- **Radial keyboard:** Settings > Layout has a switch, for each way up, to put the letters in two circles for each thumb. The twelve commonest are in the inner ones, with Space in the middle. Slide to a neighbour before letting go to correct a miss; holding still gives the corner symbol and accents. In landscape it can be split as well.
- **Shortcuts:** buttons that press keys, such as Ctrl+Shift+T, or type a saved text, once added to a layout. Tap to run one, slide to see more, and hold one to change it. Settings > Shortcuts makes, orders and deletes them, and has ready-made sets to add. Each can have one of about 2,100 icons. They belong to the profile. Texts are kept on the phone unencrypted, so they're no place for a password.
- **Volume:** the PC's own volume, once added to a layout, with buttons to mute its sound and its microphone. Slide anywhere on it: it goes by how far your finger does, not to where it is, so a stray touch can't make it loud. It is sent only while it's showing.
- **Number pad:** ?123, then the key with the dots. ABC goes back. On a split keyboard the digits are under the right thumb.
- **Clipboard history:** the clipboard button, left of the typed text (or at the bottom without that), shows what was copied on the PC lately, as on Win+V, in place of the keyboard (or its left half, if split). Tap something to paste it on the PC. Hold a text to copy it to the phone. Windows' history has to be on: press Win+V there once. It leaves out what a program marks as private, as most password managers do, but a password copied from anywhere else shows. It is sent only while it's open. To rule it out, turn off "Let paired phones see and paste the clipboard history (Win+V)" on the PC.
- **Typed text:** the bar above the keys shows what you typed and the last shortcut; it is never saved. Of a long paste it shows the last 100 characters. Tap in it, or slide along it, to move the caret on the PC. The bin clears it, with a second tap to confirm.
- **Look:** the theme sets the colors, and any animated background takes them on. The transparency slider sets how much of it shows through the keys and buttons.
- **Settings > About** shows the last crash, if any, and why Android last ended the app, with where a native crash was. Copy puts all of it on the phone's clipboard.
- **Fn** has F1 to F12, Home, End, Page Up and Down, Delete and the media keys.

Windows doesn't let the phone control windows running as administrator unless Temoto runs as administrator too, and never UAC prompts or the lock screen.

**If the phone can't reach an idle PC,** the PC's Wi-Fi adapter may be dozing. Temoto pings the router every five seconds to keep it up, which doesn't keep the PC or its screen on. "Open connection log" in the PC app shows when phones searched, connected and left, when the screensaver came on, and when the network stopped. It has the phones' names and local addresses, stays on the PC, and never holds what was typed.

## Projects

| Project | What it is |
| --- | --- |
| `src/Temoto.Protocol` | Messages, pairing code, certificates and discovery, shared by both sides |
| `src/Temoto.Host` | The PC app: server, pairing question, `SendInput`, pictures of the screen, the open apps, the clipboard history, the volume |
| `src/Temoto.Client` | The phone app's UI and connection, without anything Android |
| `src/Temoto.Android` | The Android shell: tilt sensor, full screen, haptics |
| `src/Temoto.Desktop` | The phone app in a window, to work on it. F8 turns it |
| `tests/Temoto.Tests` | Set `TEMOTO_SHOTS` to a folder for screenshots of the UI |

`package.cmd` builds both apps into `dist`. Android builds are signed with `src/Temoto.Android/signing/temoto.keystore`, which is git-ignored: keep a copy, as an APK signed with another key won't install over this one.

## How it works

- **Rotation:** the Android window stays in portrait, but for typing in the settings, as Android's keyboard turns only with the window. The deck draws every key and button itself and moves each to its place for the new angle (`Deck/Turn.cs`, `Deck/DeckControl.cs`).
- **Security:** mutual TLS with self-signed certificates. Each side trusts only the certificate it paired with. The digits cover both certificates, and the phone commits to its random number before seeing the PC's, so someone in between can't make them match.
- **Ports:** TCP 47821 for the connection, UDP 47820 for finding PCs.
- **Letting go:** the PC releases every held key and button when a phone disconnects or is silent for six seconds.
