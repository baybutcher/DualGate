# User guide

## First start

1. Start `DualGate.exe`. If you used DS4Windows before, its settings and profiles are copied automatically.
2. If the virtual gamepad driver is missing, the **Drivers** page opens. Install what it asks for.
3. Connect a controller by cable or Bluetooth. It appears on the **Controllers** page.
4. Choose a profile for it. The profile decides which virtual gamepad games will see.

If nothing appears, check that the service is running: the button at the bottom right says **Start** when it is stopped.

## Pages

| Page | What it is for |
| --- | --- |
| **Controllers** | Connected controllers, their battery level, profile and light color |
| **Profiles** | Create, edit, duplicate, import and export profiles |
| **Auto Profiles** | Switch profiles automatically when a program is started |
| **Output Slots** | Virtual gamepads and the controllers they belong to |
| **Gamepad test** | Check buttons, sticks, vibration and other parts of a controller |
| **As the system sees it** | All gamepads currently present in Windows, real and virtual |
| **Log** | Messages of the program, useful for bug reports |
| **Drivers** | Install and remove the drivers DualGate uses |
| **Settings** | Language, theme, tray icon, autostart and supported controller types |

## Profile editor

- **Controls**: assign other buttons, keys, mouse actions or macros.
- **Special actions**: things that happen when a button combination is pressed.
- **Sticks** and **Triggers**: dead zones, curves and sensitivity.
- **Adaptive triggers**, **Audio Haptics**: trigger resistance and vibration made from sound.
- **Gyroscope**, **Accelerometer**, **Touchpad**, **Lightbar**, **Other**: the rest of the controller.

Sections that a controller does not support, such as the lightbar on an Xbox controller, are hidden.

## Common problems

### A game reacts twice to every press

The game sees both the real and the virtual gamepad. Install HidHide on the **Drivers** page, then turn on **Hide the controller** in
the card of your controller on the **Controllers** page.

### Buttons do something strange when Steam is running

Steam Input also remaps gamepads. Turn off Steam Input for the game, or for your controller type in the Steam
controller settings.

### The controller is not detected

- Check that its type is enabled in **Settings → Device Options**.
- Try another USB port or cable. Some cables only charge.
- Open Device Manager and look under "Human Interface Devices" for a disabled "HID-compliant game controller".
  Enable it with a right click.

### Something else

Open an issue and attach `dualgate_log.txt` from `%APPDATA%\DualGate\Logs`.
