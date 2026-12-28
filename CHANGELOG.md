# Changelog

All notable changes to Kadraj are listed here. Versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [1.4.0] - 2026-12-28

### Changed
- **New window.** The long list of effects is now four short tabs: Connect, Backdrop, Look and Extras. Every background, filter and frame has a small picture of what it does; with a phone connected, filters and frames show your own picture. Sliders fill from the middle and show their value.
- **One line under the preview** says whether you are live or hidden, from which phone, at what size and speed, next to **Hide me**.
- **The page on the phone** matches the new window: bigger buttons with symbols, a Start button that is easier to read, and with the phone on its side the buttons sit next to the picture instead of taking its height.
- The first screen explains connecting in three steps.
- Colours have more contrast, every control shows keyboard focus, and the short transitions switch off when animations are off in Windows.
- The FPS number counts the frames the meeting app gets, not the ones the preview had time to draw.

### Added
- **Countdown on the privacy curtain:** under "Be right back" the others can see how long you will be away (5, 10 or 15 minutes). When it runs out only the text stays; the camera never comes back by itself.
- `KADRAJ_DATA` keeps settings, pairing key and model in another folder (for development).

## [1.3.0] - 2026-12-28

### Added
- **Moving backgrounds:** Northern lights, City lights and Snow. They move slowly, are drawn in code (no video to download) and take a millisecond or two per frame.
- **Keep me in the middle:** the picture follows you when you move, like a camera operator: it zooms in gently, leaves room above your head, ignores small movements and widens again when you leave. Works with and without a background, and with an upright phone it finds the right part of the tall picture. It runs on this PC with the model the backgrounds already use.
- **Privacy curtain:** press **Hide me** and the others see a "Be right back" card instead of your camera, until you press again. You can write your own text. The card doesn't depend on the phone, so it stays even if the phone disconnects. It hides the picture only, not the microphone.
- **Shortcuts that work during a meeting:** Ctrl+Shift+F9 hides or shows you, Ctrl+Shift+F10 turns the blurred background on or off, Ctrl+Shift+F11 goes to the next filter. They can be switched off, and Kadraj says so when another program already uses one.
- **New version?** next to the version number asks GitHub when you press it and opens the download page. Kadraj never checks by itself.

### Fixed
- The app said the background model is a 25 MB download; it is about 15 MB.

## [1.2.0] - 2026-12-26

### Added
- **Slow Wi-Fi:** the phone page now sends a lighter picture when the network can't keep up, instead of stuttering, and goes back to full quality on its own.
- **Battery warning** on the phone page at 20% and below (Android browsers; iPhone doesn't share the level).

## [1.1.0] - 2026-12-23

### Added
- **Green screen** background: a pure green that filters never tint, ready to key out in OBS or a video editor.
- **Brighten dark rooms:** lifts the picture when there isn't enough light and leaves a bright room alone. The change is gradual, so the picture doesn't pump.
- Unit tests for the effects, the local-network rule, the certificate and the phone page's policy; CI runs them.

### Changed
- Runs on **.NET 10** (long-term support until November 2028) instead of .NET 9, whose support ends in November 2026. The download still includes the runtime, so nothing extra needs installing.
- The download is about 12 MB smaller: DirectML's debug symbols and ONNX Runtime's import library are no longer included.
- QRCoder 1.10.0.

## [1.0.0] - 2026-09-30

First public release.

### Added
- **Phone as a webcam:** the phone opens a page in its browser (no app). Scan the QR code, tap Start. Supports front and back camera, 720p/1080p and the flashlight, and keeps the screen awake.
- **Virtual camera for Windows 11:** appears as "Kadraj" in Zoom, Teams, Discord, browsers and other camera apps while Kadraj is open. It shows a "waiting for a phone" card when no phone is connected.
- **AI background:** blur (adjustable), Studio, Sunset or your own picture. Uses Robust Video Matting on the GPU (DirectML, ~15 ms per frame), falls back to the CPU, and cleans colour from hair edges.
- **Filters:** Normal, Vivid, Warm, Cool, Cinematic, Vintage, B&W, Noir, plus brightness, contrast and saturation.
- **Frames:** Minimal, Polaroid, Film, Neon, Viewfinder or your own PNG, in six accent colours.
- **Name tag** with name and title, plus mirror and fill/fit.
- WYSIWYG preview: it shows exactly what the camera sends.
- English and Turkish UI (`KADRAJ_LANG` to override).

### Security
- Only phones on the local network and with the pairing key can connect. **Reset pairing** makes a new key.
- The pairing key and certificate are encrypted with DPAPI.
- The phone page is served with a strict CSP.
- Camera frames pass through memory only the user, SYSTEM and the camera service can open.
- The elevated camera setup runs system tools by full path.

[1.4.0]: https://github.com/cankaragoz11/kadraj/compare/v1.3.0...v1.4.0
[1.3.0]: https://github.com/cankaragoz11/kadraj/compare/v1.2.0...v1.3.0
[1.2.0]: https://github.com/cankaragoz11/kadraj/compare/v1.1.0...v1.2.0
[1.1.0]: https://github.com/cankaragoz11/kadraj/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/cankaragoz11/kadraj/releases/tag/v1.0.0
