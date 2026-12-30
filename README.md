<img src="src/Assets/logo.png" alt="VCG Capture logo" width="128">

# VCG Capture

A Windows app for recording VHS, Hi8 and other analog tapes from a USB capture
device to a lossless file, with sound and picture kept in sync.

It leads you through six short steps, and it writes down every frame it inserts
or drops, with the time, the frame number and the cause.

![Where VCG Capture fits: analog media, VCG Capture, interlaced file, VCG Deinterlacer, progressive output](src/Assets/splash.png)

> **Test version 0.10.3.** It has been used on real tapes with two devices, on
> one Windows 7 PC, in NTSC. [What has been tested](#what-has-been-tested) says
> what is proven and what is not. Make a short recording and check it before
> you trust it with a tape that matters.

## What it is for

A tape does not play at a perfectly steady speed, and a capture device can miss
a frame. The capture program has to correct for both, or the sound and the
picture slowly come apart. Most programs do correct it. The hard part is finding
out afterwards what they did.

VCG Capture is built around two ideas:

- **Protect sync first**, with default settings that are safe for someone who
  has never opened a timing dialog.
- **Never change a frame without saying so.** Every recording comes with a
  plain-language report and a complete list of corrections.

The result is an interlaced master, the best copy to keep.
[VCG Deinterlacer](https://github.com/Video-Capture-Guide/VCG-Deinterlacer-2.0)
can then turn it into a progressive video for YouTube or a TV.

## What you need

| | |
|---|---|
| **Windows** | Designed for Windows 7. It also opens on Windows 11, where it has had much less testing. |
| **Capture device** | I-O DATA GV-USB2 or ATI TV Wonder 600 USB, with its own driver installed. |
| **Disk space** | About 34 GB an hour, on an NTFS or exFAT drive. |
| **Screen** | 1024x768 or larger. 800x600 works, with some scrolling. |

No codec or .NET download should be needed. Windows 7 includes .NET 3.5.1, and
Windows 10 and 11 include .NET 4.

**Other capture devices** appear in the list, whatever the brand, but have not
been tested. One can be used if it sends YUY2 or UYVY at 720x480 (NTSC) or
720x576 (PAL and SECAM). Make a short recording first and check that voices
match lips, because a fixed sound delay cannot be detected.

## Installing

1. Install your capture device's own driver. It is not included here.
2. Download the latest version from
   [Releases](https://github.com/Video-Capture-Guide/VCG-Capture/releases).
3. Run `VCGCapture-Setup.exe`. Or unzip the portable version anywhere and run
   `VCGCapture.exe`, keeping the `.config` file beside it.

The files are not digitally signed, so Windows may warn you the first time.

Before version 0.9 this app was called Easy Tape Capture. Its settings are
picked up the first time you open VCG Capture.

## The six steps

![Step 2, setting the picture and sound levels, shown in practice mode](docs/step-2-levels.png)

Close other capture programs first. **Next** is always at the bottom right.

1. **Device.** Choose your capture device, the cable that carries the picture,
   and the tape's TV standard. If there is no signal, the app tries the other
   input (S-Video or Composite) once.
2. **Levels.** Press Play on the VCR and set the brightness and contrast: **Set
   them for me**, **Adjust by hand**, or **Leave at the device's normal
   levels**. Check the sound level too. Use a typical part of the tape, ideally
   with a bright scene. The app asks again for each new tape.
3. **Sync.** The default settings suit most people.
4. **File name.** Starting with the date on the tape keeps files in order, for
   example `1994-06-12_Grandmas_Birthday`. Left empty, the file is called
   `Tape_` plus the date and time.
5. **Stop time.** Stop by yourself, or after a set time.
6. **Record.** Rewind the tape, press **Record**, then press Play on the VCR.
   In this order you cannot miss the start; trim the blank part later.

When it is finished, **Show in folder** opens the folder with the video
selected and **Show report** opens the report. **Record another** goes back to
step 2, because the device is already chosen. **Start over** clears the file
name, brightness and contrast after asking. It does not delete recordings.

Settings are hidden while recording. **View log** lists every correction as it
happens. "More than usual" means more than about one correction a minute, not
counting the first 10 seconds.

**No device to hand?** Choose **Practice mode** in step 1 to try the app with a
test picture.

## What you get for each tape

| File | What is in it |
|---|---|
| `Name.avi` | Lossless HuffYUV video and uncompressed 48 kHz sound. The name, date, device, brightness and contrast are stored inside, and show in MediaInfo. |
| `Name_report.html` | A plain-language result, the totals and a timeline. |
| `Name_frames.csv` | Every inserted, dropped or missing frame, with its time, frame number and cause. |

If a name is already in use the app adds `_2`, `_3` and so on. It never replaces
an earlier capture.

### Reading the report

- **Inserted and dropped** frames are the app's own corrections, logged as they
  happen. Frame numbers start at 0.
- **Lost** frames cannot be seen directly, so they are inferred from gaps in the
  timing. Where the picture moves enough, the app also checks whether the
  movement jumps.
- **Timing correction only** means a frame was repeated to keep the sound
  matched, but nothing was missing.
- **Repeated by the device** means the device or its driver sent exactly the
  same frame twice, often to cover one it missed. These are listed and left
  alone. A copy that differs even slightly cannot be recognised.
- **Small timing jump** marks a place where one recording ends and another
  begins, or a channel was changed. Several can add up to one inserted or
  dropped frame, and the report then says so.

If the tape signal was lost during a recording, the result is "Good", not
"Excellent".

## Picture levels

The automatic check learns how your device responds, watches the tape for about
30 seconds, then sets cautious levels. Time only counts while the tape plays.
The picture flickers for the first 8 seconds; this is normal.

**Adjust by hand** shows a live histogram, with too-dark values in blue and
too-bright values in red.

Only the area inside the dotted outline is measured. Black sidebars, letterbox
bars and head-switching noise (the distorted lines at the bottom of VHS) are
found and left out. The check never raises contrast above the device's normal
setting. Levels are remembered for each device and input, and locked while
recording.

## Sound level

Step 2 shows the sound level and, where Windows has one for the device, its
recording volume. It is the same volume as in the Windows sound settings. Set it
on a loud part of the tape: distortion cannot be repaired later, while quiet
sound can be raised in an editor.

With both devices we tested there is no slider, only the meter. When the sound
comes from the capture device itself, as it usually does with the
ATI TV Wonder 600 USB, Windows has no volume for it and the slider is not shown.

The slider is not shown for the GV-USB2 either. On our Windows 7 PC its sound is
not listed as a Windows recording device, so there is no volume to change. If a
tape is too loud, lower the level before it reaches the GV-USB2. The report says
what was found under "Sound level control".

## Sync settings

### Default

For people without a frame TBC, which is most people. The sound is the ruler and
is not stretched. A missing frame is replaced by a copy of the one before it. If
the tape and sound clocks drift apart, one frame is inserted or dropped,
typically a few times an hour.

### Expert

For people with a frame TBC between the VCR and the PC. The choices are those of
VirtualDub's timing settings, in plain words, with VirtualDub's own names in
brackets. "What you'll get" shows what they do together.

- **Sound and picture slowly drift apart.** *Stretch the sound* changes its
  speed by a few thousandths of a percent, so frames need not change. *Add or
  drop a frame* leaves the sound alone. *Leave it alone* corrects nothing.
  *Follow the tape's own speed* accepts the speed the tape really plays at.
- **A frame is missing or extra.** Repeat the last frame, and leave out a frame
  that comes too soon.
- **USB devices with built-in sound.** *Let the device keep its own sync*
  switches the first group off when the sound comes from the capture device.

Two presets fill these in:

| | Drift | Follow speed | Repeat | Leave out | Device's own sync |
|---|---|---|---|---|---|
| lordsmurf method | Stretch the sound | Yes | Yes, up to 10 | Yes | No |
| sanlyn method | (not used) | (not used) | No | No | Yes |

The lordsmurf method is VirtualDub's defaults: it keeps every frame when the
picture is steady and repairs glitches. The sanlyn method never adds or removes
a frame and counts on a frame TBC to prevent glitches; on a long tape the sync
can slip. To the best of our knowledge, these are the settings lordsmurf and
sanlyn have suggested for VirtualDub 1.9.11. Neither has used, reviewed or
endorsed this app.

If frames are missing and you chose not to repeat them, stretched sound catches
up at no more than 1% speed change. If about 6 or more are missing at once,
their sound is cut instead.

### Fixed sound delay

Some devices deliver the sound late, by the same amount all the way through. The
app cannot detect this, because it relies on the device's time stamps. It was
measured instead, by filming a wooden spoon hitting a board:

| Device | Correction | Result with the correction |
|---|---|---|
| GV-USB2 | Sound moved 105 ms earlier | Within 1 ms of the hit, on average |
| ATI TV Wonder 600 USB | None needed | Within 6 ms |

This is one unit of each device, in NTSC. To change the correction, use **Sound,
video and tools**, **Adjust sound delay**. The report shows what was used.

## PAL and SECAM

Choose the standard in step 1; the app cannot tell from the tape. Both are
recorded at 720x576 and 25 frames a second. PAL-M and PAL-N (South America) are
not supported. Your device and its driver must support the standard too, and the
app says so if they refuse.

**This has only been tested with simulated tapes.** The files are marked top
field first, which is usual for PAL. If movement looks jerky after
deinterlacing, try the other field order.

## Combine Recordings (experimental)

If you captured the same tape two or three times with this app, one capture can
fill in the frames another is missing. Open it from **Sound, video and tools**.

- Recordings can start at different moments. The app matches pictures, not time.
- The best capture supplies the timeline and the sound.
- **Restore missing frames only** (recommended) changes nothing else. **Restore
  and reduce noise** also averages every frame. With three captures, a glitch in
  one is outvoted by the other two.
- Damage on the tape itself is in every capture, so it stays.
- Your recordings are never changed. The result is a new `_combined.avi` with
  its own report.

NTSC recordings cannot be combined with PAL or SECAM ones. This tool has only
been tested with simulated tapes.

## How it captures

The app takes each frame from the capture device's driver through DirectShow,
the same Windows route VirtualDub uses. It does not record the screen. The
picture on screen is a separate copy that can skip frames without affecting the
file. It shows one of the two fields of each frame, so it has half the vertical
detail. The file keeps both fields, interlaced, exactly as they arrived.

Recordings are held in memory while the drive is busy or waking up: about 30
seconds of video. While a device is connected and nothing is recording, the app
also writes a tiny temporary file once a minute so the drive does not go to
sleep. The report's "Longest wait for the drive" shows the worst pause.

### If the PC's own timer is wrong

Windows has a fast timer that many programs rely on. It measures that timer's
speed once, when the PC starts, and it can get it wrong. On our Windows 7 PC it
once ran at 64% of its real speed, and versions up to 0.10.2 then dropped about a
third of the frames.

Since 0.10.3 the app no longer uses that timer. It also keeps the device's time
stamps when they prove themselves: they advance by the length of the sound, and
picture and sound agree. The app still checks the timer. If it is wrong you see a
warning before you record, because other capture programs may be affected.
Restarting the PC cleared it for us. The report's "PC timer check" line shows the
result.

## If the sound does not open

The app tries several ways, and both places a device may offer its sound. For
the ATI TV Wonder 600 USB, use **The capture device**. Close other capture
programs first. If nothing works, a small text file on the desktop, "VCG Capture
sound details.txt", says what the device answered.

## What has been tested

| | Status |
|---|---|
| Recording and the level check, NTSC, Windows 7 | Real tapes, on both devices |
| A six-hour EP tape | Real tape, ATI 600. Sync still good at the end, judged by eye |
| Sound delay | Filmed and measured, on both devices |
| Protection against a wrong PC timer (0.10.3) | Simulated only. The fault itself was real |
| Recording volume slider | Not available with either tested device |
| Expert sync settings, including stretching the sound | Simulated tapes only |
| PAL and SECAM | Simulated tapes only |
| Combine Recordings | Simulated tapes only |
| Other capture devices | Not tested |

[How VCG Capture was built, and how far you can trust its frame
counts](docs/how-vcg-capture-was-built.md) has the measurements, the bugs the
tests found, and a comparison with VirtualDub.

**The most useful thing you can send** is a report from the same tape captured
twice, with this app and with VirtualDub. Open an
[issue](https://github.com/Video-Capture-Guide/VCG-Capture/issues) with the
`_report.html` and `_frames.csv` files, and remove anything private first.

## Building from source

Needs Windows and the .NET SDK.

```sh
dotnet build src -c Release     # src/bin/Release/net35/VCGCapture.exe
bash tests/run.sh               # the tests that need no device
```

`installer.iss` builds the installer with
[Inno Setup 6](https://jrsoftware.org/isinfo.php). Some names in the code still
say EasyTapeCapture, the app's first name.

It is written in C# for .NET 3.5, so that plain Windows 7 can run it. The HuffYUV
writer is an independent implementation and contains no code from the original
codec.

The code and the automated tests were written with Claude, Anthropic's AI model.
The requirements, the devices, the tapes and the real captures are ours.

## Licence

[MIT](LICENSE).

---

By [VideoCaptureGuide](https://videocaptureguide.com/).
