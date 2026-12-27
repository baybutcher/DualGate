<p align="center">
  <img src="docs/images/logo.png" alt="DualGate">
</p>

<p align="center">
  <a href="https://github.com/baybutcher/DualGate/releases"><img src="https://img.shields.io/badge/Download-2F6BFF?style=for-the-badge&logoColor=white&logo=github" alt="Download"></a>
  <a href="docs/USERGUIDE.md"><img src="https://img.shields.io/badge/User%20guide-0089A8?style=for-the-badge&logoColor=white" alt="User guide"></a>
  <a href="COPYING"><img src="https://img.shields.io/badge/License-GPL--3.0-5B6472?style=for-the-badge&logoColor=white" alt="License: GPL-3.0"></a>
  <a href="#donate"><img src="https://img.shields.io/badge/Donate-26A17B?style=for-the-badge&logoColor=white&logo=tether" alt="Donate"></a>
</p>

> **AI use.** DualGate is developed with AI (Claude Opus): it is used for code, tests, translations and documentation.
> I decide what goes into the program, direct the work, test the program myself and check that the features of
> DS4Windows still work. Commits made with AI have Claude as a co-author.

An improved [DS4Windows](https://github.com/schmaldeo/DS4Windows) fork: the interface has been completely
rewritten in WinUI 3, step by step, with bug fixes and new features. Use PlayStation, Xbox and Nintendo Switch
controllers in games as a virtual Xbox 360, DualShock 4 or DualSense / Edge gamepad. Profiles, macros, gyro,
lightbar, adaptive triggers and HD Haptics.

DualGate is free, based on DS4Windows 3.9.9 and not affiliated with Sony, Microsoft or Nintendo. On the first
start it copies your DS4Windows settings and profiles to its own folder, `%APPDATA%\DualGate`. The originals
are left untouched.

See the [user guide](docs/USERGUIDE.md) for help.

## Bluetooth in, wired out

Many games enable the full DualSense feedback only when the controller is connected by cable. DualGate reads your
controller over Bluetooth and shows the game a virtual **wired** DualSense with its own sound card, so the game
turns on everything it has:

- **DualSense / Edge:** HD Haptics and adaptive triggers from the game go back to the controller over Bluetooth
- **DualShock 4, Xbox and other controllers:** HD Haptics are converted to ordinary vibration

This needs the usbip-win2 driver, a DualSense or DualSense Edge as the emulated gamepad and "HD vibration through
audio" turned on in the profile. The speaker and the microphone of the controller are not supported.

## Fixed DS4Windows bugs

- Memory corruption while reading a controller, which could crash the program
- Window freezes when changing the emulated gamepad after a reconnect
- Slow profile loading: about 1 ms instead of 100, without leaving extra data in memory
- Steam showed a 5% battery when the profile had special actions or remapped buttons
- Mouse acceleration did nothing on the left stick
- Gyro activation buttons were taken from the wrong gyro mode
- Extra settings of a button with a modifier were lost or moved to the normal action
- Choosing a monitor for the absolute mouse did not work
- An unknown gamepad type in a profile reset the whole profile
- Gyro drifted if the controller was moved during the first seconds after connecting
- The UDP motion server could send leftovers of older packets
- Hiding the controller could ask for administrator rights on every start; with HidHide it no longer does

## New features

Compared with DS4Windows 3.9.9:

- New WinUI 3 interface with light and dark themes; the language changes without a restart
- Virtual DualSense, DualSense Edge, Xbox One / Series and Switch 2 Pro gamepads through usbip-win2
- Xbox controllers as input: cable, Bluetooth and wireless receiver
- Adaptive trigger editor with ready-made effects, a force graph and a test on the controller
- HD Haptics: detailed DualSense vibration from games, converted to the two motors on other controllers
- Audio Haptics: vibration from the sound of the game
- Trigger effects from DSX game mods
- Gamepad test: buttons, stick drift, vibration, haptics, touchpad and a 3D gyro model
- "As the system sees it" page: shows which gamepads Windows and games can see
- Hiding the real controller through HidHide in one click, separately for Bluetooth and cable
- "Drivers" page: installs the drivers and checks their SHA-256
- Auto profiles find Steam and Riot games and the programs pinned to Start
- The profile editor shows the connected controller: DualShock 4, DualSense, Edge, Xbox or Switch
- Macros can be tested before saving; button combinations can be recorded from the controller
- Gyro calibration is remembered for each controller

## Screenshots

| Quick settings: profile, emulated gamepad, lightbar and Audio Haptics on one page |
|---|
| ![Quick settings](docs/images/controllers.png) |

| Button remapping | Choosing an action |
|---|---|
| ![Button remapping](docs/images/profile-controls.png) | ![Choosing an action](docs/images/remap-controller.png) |

| Sticks: dead zones and curves | Triggers: dead zones and curves |
|---|---|
| ![Sticks](docs/images/profile-sticks.png) | ![Triggers](docs/images/profile-triggers.png) |

| Adaptive triggers | Audio Haptics |
|---|---|
| ![Adaptive triggers](docs/images/profile-adaptive-triggers.png) | ![Audio Haptics](docs/images/profile-audio-haptics.png) |

| Gamepad test | Gyroscope test |
|---|---|
| ![Gamepad test](docs/images/test-gamepad.png) | ![Gyroscope test](docs/images/test-gyroscope.png) |

| Lightbar | Macros |
|---|---|
| ![Lightbar](docs/images/profile-lightbar.png) | ![Macros](docs/images/macro.png) |

## Languages

English, Arabic, Chinese (Simplified and Traditional), Czech, Dutch, Finnish, French, German, Greek, Hebrew,
Hungarian, Indonesian, Italian, Japanese, Malay, Polish, Portuguese (Portugal and Brazil), Russian, Spanish,
Swedish, Turkish, Ukrainian and Vietnamese.

The new interface was translated into all of these languages by Claude Opus (Anthropic); some texts come from the
DS4Windows translators. Native speakers have not checked the translations yet, so corrections are welcome.

## Requirements

- Windows 10 version 1809 or newer, x64
- A virtual gamepad driver: the "Drivers" page shows what is missing

Release builds include .NET and the Windows App Runtime, so nothing else has to be installed.

## Build

You need the .NET SDK with support for C# 14.

```
dotnet publish DualGate.UI/DualGate.UI.csproj -c Release -p:Platform=x64 -o publish
dotnet test DualGateTests/DualGateTests.csproj -p:Platform=x64
```

- `Core` is the engine: devices, profiles, mapping and emulation.
- `DualGate.UI` is the interface.
- `DualGateTests` contains the tests.

## Special thanks

- [ZerkSense5](https://github.com/florinp93/ZerkSense5) by florinp93 (MIT): the USB/IP server and the virtual
  DualSense with its sound card, the basis of adaptive triggers, HD Haptics and Audio Haptics, and the design of
  the color picker
- [DS4Windows fork](https://github.com/hbashton/DS4Windows) by hbashton (GPL-3): ready-made trigger effects, the
  bass mode of Audio Haptics, conversion of HD Haptics to two motors and the layout of the "Controls" page
- Both projects: support for DSX game mods
- [VIIPER](https://github.com/Alia5/VIIPER) by Alia5 (GPL-3): protocols of the virtual Xbox One / Series and
  Switch 2 Pro gamepads
- [dualsense-tester](https://github.com/daidr/dualsense-tester) by daidr (MIT): DualShock 4 and DualSense pictures
- [usbip-win2](https://github.com/vadimgrn/usbip-win2), [ViGEmBus](https://github.com/nefarius/ViGEmBus),
  [HidHide](https://github.com/nefarius/HidHide) and [FakerInput](https://github.com/Ryochan7/FakerInput): drivers

The full list of third-party code is in [NOTICE.txt](NOTICE.txt).

## Credits and license

Based on the work of Jays2Kings, Ryochan7, schmaldeo and the other DS4Windows [contributors](contributors.txt).

GNU General Public License version 3, see [COPYING](COPYING).

## Donate

USDT TON (GRAM): `UQBDkxn_RaggiTbwiZsNYpE0ZlP7Nb5I_xa5jRMkBzCTH1JC`

USDT TRC20: `TUeeUxuZKt1aBExVU9QdsMD9k8qMhEJwSW`
