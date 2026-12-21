# HouseHue for Mac

[Download HouseHue-macOS.zip](https://github.com/ConHNation/HouseHue/releases/download/mac-v2.1.1/HouseHue-macOS.zip) · [Seven-channel fixture](../Fixtures/Hayden_Productions@HouseHue.gdtf)

Universal application for macOS 13 or later, both Apple silicon and Intel. No Node.js, Homebrew or installer required. The Windows and Node editions are separate.

## Installation

1. Double-click the ZIP and drag HouseHue.app to Applications. Quit any older copy and stop any Node version listening on the same port.
2. Open HouseHue. This build is ad hoc signed and has no Apple Developer ID or notarization. If macOS alerts you, follow [Apple's guidance](https://support.apple.com/en-us/102445) and proceed only if you trust and have verified the download. The release includes a SHA-256 checksum.
3. Allow local network access when macOS asks. Keep the app on a trusted LAN. Pair again on this Mac, as Windows credentials stay on Windows.

## First show

- In Hue, make a room or zone for the intended lamps on a single bridge. Exclude emergency and exit lighting. Have manual control available.
- Click **Find bridge** for online discovery or enter its local IPv4 address. Press the bridge link button and click **Connect**. Select the room or zone. The bridge key and first-pairing certificate fingerprint are saved in this Mac's login Keychain. If the verified bridge certificate changes, forget the old pairing and pair again.
- In **Console settings**, use the Mac address on your lighting network. If MA3 runs on the same Mac, choose that interface in **Use this Mac for grandMA3**. For another machine, enter its sender IPv4 separately.
- With MA3 output unlocked, set one sACN Output Unicast row for local universe 1, amount 1, sACN universe 1, destination the Mac LAN IP. Match HouseHue universe 1, address 1 and patch at 1.001, or use another available range. Art-Net unicast is also available, normally starting at absolute 0. A busy port may require another protocol or a separate computer.
- Test in Preview. A frame of 128 / 0 / 0 / 0 / 255 / 50 / 0 means half brightness, warm white, five seconds and shutter open. Confirm Snap in MA3 or set the seven channels to zero individual MA fade. RGB selects color, channel 5 works when RGB is zero, channel 6 is tenths of a second, and shutter 128–255 blacks out the entire group.
- Start on a small test group. **Start live control** applies the current look after confirmation. **Full white** stops console control and requests 100% at approximately 3000 K. It waits for any pending request. Restart live control explicitly to hand back to MA3.

## During a show

The HH menu opens the window, exports diagnostics and quits. Green indicates live, yellow preview/manual, red a detected fault. Closing the window keeps the app running. Launch at login requires macOS approval. Live mode requests idle sleep prevention. Stop or signal loss holds the last commanded look. Five seconds without DMX or a terminated stream returns to Preview. Check the room visually before restarting.

Only the latest pending normal look is sent at one-second intervals. Immediate off bypasses this interval. The bridge health poll runs about every 30 seconds. Ethernet address recovery follows one unambiguous replacement on the same adapter. Update the console destination if it changes. Saved bridge recovery can query Hue discovery and requires the pinned certificate.

Save diagnostics exports a local text report with channel values, connection events and error codes. No automatic upload. Logs rotate in ~/Library/Application Support/HouseHue. macOS also maintains its own crash reports.

## Build

On a Mac with Xcode command-line tools, run `bash macOS/build.sh` from the repository root. The build runs packet and GUI checks before release. Run `bash macOS/verify.sh` to test TLS pairing, a simulated 45-light zone, a fade and blackout. Real MA3 and Hue hardware must be tested at the venue.
