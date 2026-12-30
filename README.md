<p align="center">
  <img src="docs/banner.png" alt="Offhand. The controls for your other hand. A tablet and a phone show buttons and dials." width="100%">
</p>

<p align="center">
  <b>Your phone becomes a deck of buttons, sliders and dials for the program you are using.</b><br>
  Switch programs on your PC, and the controls switch too. Nothing to install on the phone.
</p>

<p align="center">
  <a href="https://github.com/IT8055/offhand/releases/latest/download/Offhand.exe"><b>Download Offhand.exe</b></a> (Windows 10 and 11, 64-bit)<br>
  <a href="https://github.com/IT8055/offhand/releases/latest">What is new</a> · <a href="https://walker-jones.eu">walker-jones.eu</a>
</p>

<p align="center">
  <a href="https://github.com/IT8055/offhand/raw/main/docs/offhand-film.mp4"><img src="docs/offhand-film.jpg" alt="The film about Offhand: a phone next to a TV sends the PC's picture and sound to the TV. A play button is in the middle." width="100%"></a><br>
  <b><a href="https://github.com/IT8055/offhand/raw/main/docs/offhand-film.mp4">Watch the film</a></b> (1 minute, with music, downloads as an MP4)
</p>

<p align="center"><sub>The phone, tablet, monitor and editor screens are the real thing. The PC programs and the TV are drawn for the film.</sub></p>

## How it works

<p align="center">
  <img src="docs/offhand-demo.webp" alt="A finger taps Comment on a phone and a line of code is commented out. Blender opens and the phone changes to Blender controls; turning a dial orbits the view. In DaVinci Resolve a jog wheel moves the playhead." width="100%">
</p>

<p align="center"><sub>The phone, tablet and monitor screens are the real thing. The PC programs are drawn for the demo.</sub></p>

| 1. Scan | 2. Work | 3. Make it yours |
|:---:|:---:|:---:|
| <img src="docs/step-connect.png" alt="The Devices window with a QR code, a typed code and three connected devices"> | <img src="docs/step-switch.png" alt="The same phone showing VS Code controls and then DaVinci Resolve controls"> | <img src="docs/step-edit.png" alt="The Offhand editor with a phone preview"> |
| Start Offhand, choose **Connect a device**, and point your phone's camera at the code. | The phone shows the controls for the program in front, and follows you when you switch. | Drag buttons and dials onto the preview. Changes show on your devices straight away. |

## Start

1. Download [Offhand.exe](https://github.com/IT8055/offhand/releases/latest/download/Offhand.exe) and run it. There is no installer. The editor opens, and an icon appears next to the clock.
   Windows may say it protected your PC, because the file is not signed. Choose **More info**, then **Run anyway**.
2. The first start makes screens for programs it finds on your PC. That can take half a minute.
3. Choose **Connect a device**. If there is a firewall notice, press **Allow** and approve the Windows prompt.
4. Scan the QR code with your phone. It must be on the same network as the PC.

Use **Add to Home Screen** in the phone's browser to open the deck without the address bar. On an iPhone, the home screen version may ask for the code once more.

## Make your own screens

<p align="center">
  <img src="docs/editor.png" alt="The editor, with numbered markers" width="100%">
</p>

1. **Screens.** Each one belongs to one or more programs. **In front** marks the program you are using now.
2. **The preview.** Click a control to change it, or drag it somewhere else. Look at it as a phone, sideways or on a monitor.
3. **Actions.** Drag one onto the preview, or click to add it. Make your own, or pick a ready-made one.
4. **Pages.** Buttons and dials each have their own pages. On the phone, swipe between button pages or tap a name.
5. **Export.** Save a screen as an `.offhand` file, to keep a copy, move it to another PC or give it to somebody.

### Export and import

**Export** puts a whole screen in one file: its buttons, dials, pages and pictures. To add one, choose **Import a screen**, or drop the file on the editor. Before it is added, Offhand lists every program, command and text in it, so you can check a screen that came from somebody else.

### One button, many steps

<table>
  <tr>
    <td width="42%"><img src="docs/macro-steps.png" alt="A macro with five steps: Ctrl+S, run npm test, Ctrl+Shift+P, wait 300 ms, type Git: Push"></td>
    <td>
      <b>This button saves the file, runs the tests and pushes the code.</b><br><br>
      Press <b>Record keys</b> and do it once, or add steps yourself: keys, text, clicks, programs, commands and waits.<br><br>
      <b>Try it</b> runs the steps from the editor.<br><br>
      The same button can do something else when you hold it, and a third thing while Fn is on.
    </td>
  </tr>
</table>

| Action | What it does |
|---|---|
| **Shortcut** | Any keys, several presses in a row (`Ctrl+K, Ctrl+S`), or keys held for as long as you press |
| **Macro** | Keys, text, clicks, programs, commands and waits, in order. Record keys or add steps |
| **Command** | Any command line, in Command Prompt or PowerShell. It can show the result on your phone |
| **Type text** | Snippets, signatures and replies |
| **Open**, **Switch to program** | Programs, files, folders and web pages |
| **On and off** | Two actions that take turns |
| **Mouse** | Clicks, scrolling, and holding a button |
| **Sound and Windows** | Volume of the PC, the microphone or one program, media keys, brightness, windows and desktops |

Dials can be round, a fader or a jog wheel. Turning one can press keys, scroll, or change volume or brightness.

### Sliders, pickers and a trackpad

<p align="center">
  <img src="docs/controls.png" alt="A tablet with sliders for volume, a lamp, a fan and exposure, two steppers, a tool picker, a colour, three choices side by side and a trackpad. A phone shows the colour picker." width="100%">
</p>

| Control | What it does |
|---|---|
| **Slider** | Volume, brightness, a shortcut for each direction, or any number you choose. Make it tall and it stands upright |
| **Stepper** | Minus and plus, with the value between them. Hold to repeat |
| **Picker** | One choice out of several, as a list that opens or side by side. Each choice has its own action |
| **Colour** | Pick a colour. Its code is typed, copied or put into a command |
| **Trackpad** | Moves the mouse. Tap to click, tap with two fingers to right-click, move two fingers to scroll. To drag, tap, then touch again and move |

Write `{value}` in a command or text, and the number or colour goes in its place: `lamp --brightness {value}`. Every control, plain buttons too, can be up to four slots wide and four high.

## A remote for the sofa

<p align="center">
  <img src="docs/remote.png" alt="Three phones: a trackpad with mouse buttons and a box to type in; typing into Chrome with the phone's own keyboard under a trackpad; and lists to choose the screen, the sound and the microphone." width="100%">
</p>

For a PC on the TV or across the room, or any time you want a mouse and keyboard on your phone. In the editor, choose **Add mouse and keyboard** at the bottom left, or **New screen** and then **Remote**. Your devices get a button for it at the top. One tap opens it, whatever program is in front, and another tap goes back.

- **Trackpad** with left and right buttons. Set the pointer speed on the phone, in the menu at the top right.
- **Keyboard.** Tap the box under the trackpad and type with your phone's own keyboard. Swipe typing, corrections and emoji work too. Esc, Tab, arrows, Ctrl, Alt and Shift are above it, and the trackpad stays in reach. The crossed-out eye hides what you type, and stops the phone from learning it.
- **Screen and sound.** Choose the monitor or TV, the speakers and the microphone with one tap. Each screen remembers its speakers, so going to the TV moves the sound there too.
- **Lock**, **Screens off** and **Sleep** are on the **Power** page. **Sleep** and **Close window** ask for a second tap.

It is a screen like any other: change it, or use its controls on your own screens. They are in the editor under **Sliders and pickers**, with more buttons for it, such as arrow keys and browser tabs, under **Remote**. Any screen can have a button at the top, and any button can ask for a second tap.

### Sign in to Windows from the sofa

<p align="center">
  <img src="docs/signin.png" alt="Two phones: the sign-in panel with a trackpad, keys and hidden text, and the deck with an orange button that opens the panel." width="70%">
</p>

Unlock the PC, sign in after a restart, and answer Windows' approval prompts, from devices you choose.

1. Connect the phone, then open **Devices** in the editor.
2. Under **Sign in to Windows**, switch the phone on and approve the Windows prompt. The first time, this adds a small Windows service.
3. Lock the PC with Win+L. The panel opens on the phone. Tap the trackpad once, then type your PIN or password.

The panel comes and goes by itself. After a restart the usual address works before anyone has signed in. Turn on **Start with Windows** in Settings, so that your screens come back once you have. When a program that runs as administrator is in front, an orange button at the top opens the same panel, because Windows ignores input from normal programs there.

Keep a real keyboard within reach for the first try. The panel cannot wake a sleeping PC, press Ctrl+Alt+Del, or work before Windows has loaded, such as for a BitLocker PIN.

## On any screen

<p align="center">
  <img src="docs/screens.png" alt="Offhand on a monitor, a tablet and a phone at the same time" width="100%">
</p>

The page fills whatever it opens on. Connect as many devices as you like. Each one can follow the program in front, or always show one screen: a fixed dashboard on a tablet, while the phone follows you. **New dashboard on this PC** opens a deck in its own window for a second monitor.

## Good to know

- **After a restart** your devices connect again by themselves. Turn on **Start with Windows** in Settings so Offhand is there when they do.
- **If the PC gets a new network address**, scan the QR code again. To avoid that, reserve the PC's address in your router.
- **Programs that run as administrator** ignore shortcuts from normal programs. To control them always, turn on **Start with Windows** and **As administrator** in Settings: Windows asks once, not at every start. To do it just this time, right-click the Offhand icon and choose **Restart as administrator**, or use the sign-in panel.
- **The sign-in screen and Windows' own approval prompts** need the sign-in panel. Your own screens cannot control them.
- **Brightness** works on laptop screens, and on monitors that accept it over the cable (DDC/CI).
- **If the phone goes to sleep**, set its auto-lock to a longer time. Offhand asks it to stay awake, but some phones ignore that.

## Safety

- **Encrypted.** What you press, your screens, program names and window titles travel encrypted (AES-256-GCM), with new keys for every connection.
- **The QR code holds the key**, which is never sent over the network. Treat a picture of it like a password. **Make a new code** stops old ones from adding devices, and removing a device shuts it out.
- **Devices can only use what is on your screens.** They send which control you touched, and a number or a colour where a control needs one. They cannot send commands of their own, and screens can only be edited on the PC.
- **A trackpad or keyboard on a screen gives more.** Any device you connected can then do what a mouse and keyboard can. There is none until you add one, or the Remote.
- **Signing in is off until you add a device**, and every device needs your approval in Windows. Each gets its own 256-bit key, which only the system and administrators can read on the PC. What you type goes from the phone straight to the service, encrypted: the normal Offhand program does not see it and cannot approve prompts. The service only accepts devices on your home network. Removing a device, or switching it off in **Devices**, takes effect at once.
- **A device that may sign in is a key to your PC.** Whoever holds it unlocked can approve prompts and use whatever you left open. Do not add one on a PC where others decide about security, such as at work. **Remove the sign-in service** in **Devices** takes the service, its keys and its firewall rule off the PC.
- **Starting as administrator is off until you turn it on.** Every device you connected can then also control administrator programs, and buttons with a command run it as administrator. Programs, files and links that a button opens still start with normal rights. Windows starts a copy in `C:\Program Files\Offhand` that other programs cannot change.
- **Use it on networks you trust**, and do not forward its port to the internet. The empty web page itself is sent over plain http, because phones warn about https pages from a PC at home. It is the same for everyone, so somebody listening learns that you use Offhand, not what you do. Somebody who can also change traffic on your network could send your phone a fake page.
- **No account and no tracking.** The only thing Offhand looks up on the internet is the newest version number, on GitHub. You can turn that off in Settings.

Screens and settings are in `%APPDATA%\Offhand`. The sign-in service, and the copy that starts as administrator, are in `C:\Program Files\Offhand` if you use them. Deleted screens are kept in its `deleted` folder.

## Build it yourself

You need Windows and the .NET 10 SDK.

```powershell
dotnet test tests/Offhand.Tests
dotnet publish src/Offhand -c Release -o publish --self-contained
```

To work on the web pages, run with `--www src/Offhand/wwwroot` and reload the page after a change. Use `--data <folder>`, `--port <number>` and `--local` (this PC only) to run a second copy for testing. For the sign-in panel without a Windows service, make a folder with a `signin.json` that holds `{"port":8790}`, run `Offhand.exe --signin-test-host <folder>`, and add `--signin <folder>` to the second copy.

## More like this

Offhand is made by Gary Walker-Jones, who makes one small app a week. See the others at **[walker-jones.eu](https://walker-jones.eu)**.

Something not working, or an idea? [Open an issue](https://github.com/IT8055/offhand/issues).

## Licence

Offhand is free to use, change and share, at home or at work, under the [MIT licence](LICENSE). Keep the copyright notice when you pass the code on. The libraries, icons and font it includes keep their own licences, listed below.

## Credits

Icons: [Lucide](https://lucide.dev) (ISC). Type: [Instrument Sans](https://github.com/Instrument/instrument-sans) (OFL). Libraries: Preact and htm, noble-ciphers, WebView2, NAudio and QRCoder. The film's music was made with [ACE-Step 1.5](https://github.com/ace-step/ACE-Step-1.5), an AI model (MIT). The licences of the libraries, icons and font are in [licenses.txt](src/Offhand/wwwroot/licenses.txt), and in the app under About.

Program names and icons belong to their owners. Offhand is not connected to any program shown here.
