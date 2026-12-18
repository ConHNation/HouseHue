# HouseHue • grandMA3 onPC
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
