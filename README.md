# HouseHue 2.0 • Hayden Productions

Control a Philips Hue room or zone from one seven-channel grandMA3 fixture.

**[Download HouseHue.exe for Windows](https://github.com/ConHNation/HouseHue/raw/refs/heads/main/Windows/HouseHue.exe)** · [Operator guide](Windows/START-HERE.txt) · [SHA-256](Windows/SHA256.txt)

Windows 10/11 with .NET Framework 4.8. Open the single file. No installer or Node.js required. This unsigned preview build may trigger a Windows warning. Follow your venue's software policy.

### Windows operator controls

Keep HouseHue.exe in a permanent folder. If a previous version is running, exit it first. Open the new file and check **Launch with Windows** once to start in the tray at sign-in for this Windows account. Each launch begins in Preview. If you move the file, enable startup again from the new location.

- **Hide to tray**, minimize, or click X to keep HouseHue running. Live output continues. Double-click the D near the clock or open the app again to restore it. Only one copy runs per Windows session. Right-click the D and choose **Exit HouseHue** to quit.
- **Health** checks the paired bridge about every 30 seconds. For the selected group it counts light resources and reports offline or impaired connections separately from unknown status. A powered-off light may report a connectivity issue. This is bridge-reported connectivity and does not verify the physical output of a cue.
- **Save diagnostics** in the window or tray menu exports a local text file. After a problem, save it promptly and attach it to your support chat with the approximate time and what you expected. Nothing is uploaded automatically. The report includes UTC events, protocol, universe, address, signal status, frame count, sent channel values, acknowledgments and error categories. It excludes bridge keys, certificate pins, names and IP addresses. Recent history rotates between two roughly 512 KiB logs under %LOCALAPPDATA%\Hayden Productions.

### Running a show

1. Open HouseHue. It starts in Preview and reconnects to your saved bridge.
2. Check the group name and the incoming MA3 level. If the level is zero or the shutter is closed, starting live will switch off the group.
3. Click **Start live control** and confirm. **Stop live control** leaves the lights at their last commanded look.

![HouseHue in preview with a simulated MA3 signal](Windows/preview.png)

### First time on this PC

Create a Hue Zone named House Lights on one bridge. Add the bulbs you want to move together. Existing rooms can stay as they are. Select that zone in HouseHue. One seven-channel fixture drives one group, with one bridge request per look. Group delivery is wireless and may vary by lamp.

On the same PC, start grandMA3 onPC with output unlocked and an active session. In HouseHue open Console settings. Choose sACN, select the LAN address used by MA3, click Use this PC for MA3, then Apply and preview. New installations default to sACN. Existing Art-Net settings are retained until changed.

In MA3 DMX Protocols > sACN, enable output on the matching interface. Add one enabled Output Unicast row. Destination IP is the PC address shown in HouseHue. Example patch 1.001 uses local universe 1, amount 1, sACN universe 1 and HouseHue address 1. Use free channels. Keep your other Art-Net outputs unchanged. Avoid sending the same sACN universe from multiple applications. HouseHue uses UDP 5568 only in this mode.

If the port is busy, check for another receiver or MA3 sACN input using it. Do not disable inputs needed by the show. Fallback is Art-Net unicast on both ends (absolute 0, address 1) or a separate PC. Verify Preview before going live. The app holds the last look and exits live on stream termination or five seconds of signal loss.

 Click **Find bridge** (uses Philips Hue's online discovery service) or enter the bridge IP from the Hue app. Press the physical bridge button, click **Connect** and choose the group. Settings are saved for this Windows user. Test a small group before using the whole room.

If MA3 is missing, check **Console settings** and the destination on MA3. After five seconds without signal, HouseHue drops back to Preview. A failed bridge command also stops live control. Confirm the room visually and restart live control after recovery. Keep the Hue app available. Exclude emergency and exit lighting.

The compiled Windows app was tested under Mono with simulated sACN, Art-Net and Hue HTTPS traffic. Windows sign-in, tray, single-instance behavior, native Windows, real bridge discovery and real lamp response need on-site verification. See [Windows source](Windows/HouseHue.cs). Hayden Productions artwork remains its owner's property.

## Mac and Node.js edition
One Hue v2 room or zone on one bridge. Adapted from https://github.com/sinedied/dmx-hue (MIT, see LICENSE). Standalone Node.js 22+ build. No npm dependencies. Stop stock dmx-hue first.

## Mac setup
1. In Hue create a zone called House with only the intended lamps. Test on a small zone first. Keep emergency and exit lighting independent. Use a trusted lighting LAN. Install Node.js LTS from https://nodejs.org.
2. Unzip, open Terminal, type cd followed by a space, drag the HouseHue folder in and press Return. Run node test.mjs for an offline check.
3. Example Mac IP 192.168.1.51 and bridge 192.168.1.52. Substitute your actual IPv4 addresses. Connect the MA wing and start an MA session. In DMX Protocols / Art-Net select the Mac network interface and enable output. Create an enabled Unicast row to the Mac IP, local universe 1, amount 1, Art-Net absolute 0. Use an unused universe and addresses. Keep the master at a safe visible level before starting live.
4. Run node house.mjs preview 192.168.1.51
5. Change the fixture. Verify ArtDMX received and changing JSON. Preview sends nothing to Hue. Stop with Ctrl+C. If port 6454 conflicts or nothing arrives, use a second computer on the LAN. Change MA destination to that computer and run preview there with receiver IP first and MA IP second. Example node house.mjs preview 192.168.1.60 192.168.1.51 0 1. Last two optional numbers are Art-Net absolute universe and first DMX address. Use identical arguments for live.
6. Run node house.mjs pair 192.168.1.52 and follow button prompt. Select the zone by number. Pairing trusts the first bridge certificate and saves its fingerprint and secret key in ~/.househue.json. Keep private. Pair again to switch zones or after verifying a certificate change.
7. Run node house.mjs live 192.168.1.51 only when ready. The first valid frame applies immediately, including all zeros turning the zone off. Ctrl+C or signal loss leaves the last look in place, including any fade underway. Use Hue app for manual recovery after stopping. After manual changes, restart or change the DMX target to resync.

## Build a custom fixture in MA3
Menu > Patch > Fixture Types. Create HouseHue with one mode, one geometry and seven consecutive 8-bit channels on it. Assign offsets 1–7. Default all to zero. This is a manual profile recipe. Use raw DMX readout for calibration.

|Offset|Suggested attribute|Raw DMX function|
|---|---|---|
|1|Dimmer|0 off, 1–255 brightness|
|2|ColorRGB_R|Red|
|3|ColorRGB_G|Green|
|4|ColorRGB_B|Blue|
|5|ColorTemperature|Only with RGB 0/0/0. 0 cool to 255 warm, 153–500 mirek|
|6|Control1 or unused control attribute|0–255 in tenths of a second|
|7|Shutter1|Open 0–127, Blackout 128–255|

Set channel 7 to snap, default and highlight 0. Add two channel sets within a full-range shutter function. Name them Open and Blackout. Select them in MA3's calculator or Smart view. Store 255 to close, explicitly store 0 to reopen because values can track. Check the DMX sheet at 1.007 when patched at 1.001. This shutter only affects the selected Hue group. It does not change MA's master. When reopened the current DMX look is applied with channel 6 timing. If master is zero it stays dark.

## Rehearsal
Start preview with 128/0/0/0/255/0/0 for warm white at half. Change only the last byte to 255 for immediate off, then 0 for open. Test on a small zone before pairing the full group. Check every lamp. For a five-second fade out, snap the MA cue to master 0, channel 6 raw 50 and shutter open. MA cue fade should be zero so Hue performs the fade. RGB sets chromaticity, master sets brightness. Lamp capabilities vary.

Normal changes coalesce to about one group request per second. Immediate off bypasses the normal interval but waits for an in-flight request. Wireless delivery, same-Mac routing and exact timing need on-site testing. Avoid rapid chases. The receiver accepts unicast ArtDMX from the specified source IP only, with no ArtPoll discovery. Monitor Terminal for errors. A successful group request does not confirm each bulb responded.
