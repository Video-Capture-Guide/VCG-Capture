# How VCG Capture was built, and how far you can trust its frame counts

*A technical write-up for people who already know what a dropped frame is.*

VCG Capture records analog tape from a USB capture device to lossless HuffYUV AVI on Windows 7, and logs every frame it inserts or drops, with the time, frame number and cause. This article covers how it works, what was tested on real tapes, what we got wrong, how it compares with VirtualDub, and what is still unproven.

**The short version**

- What the app *did to your file* is logged exactly. In both captures where we checked every frame, the file contained the 11 logged copies at the logged positions and no others.
- What was *lost before the app saw it* is an estimate. No program that receives frames from a Windows driver can do better than infer it. That includes VirtualDub.
- The best evidence against silent losses is a stretch of just over two hours in a six-hour capture, in which the timing never strayed by more than about 0.02 of a frame from a straight line.
- The tests found real bugs in this app. They are listed below.

## Who did what

I (Video Capture Guide) set the requirements, supplied the devices and tapes, ran every real capture, and checked frames by eye in VirtualDub. The code, the automated tests and the frame-by-frame analysis were done by Claude, Anthropic's AI model, working to my direction. Several of the corrections below began with me looking at a frame and saying the report was wrong.

Versions 0.1 to 0.10.3 were built between 28 and 30 December 2026. All the real-tape results here are NTSC.

## Why build another capture program

VirtualDub 1.9.11 and AmarecTV both work. The problem is knowing what they did.

- VirtualDub's Timing dialog has several settings that switch each other off, and the right combination depends on whether you have a frame TBC. It shows live counters but does not save a list of events.
- AmarecTV does keep a log. Version 2.31 has a log window, and a "Make a report file" setting is described on [VideoHelp](https://forum.videohelp.com/showthread.php?p=2714198) as listing captured, dropped and inserted frames with their timing. We have not compared its log with ours on the same tape.

The goals were: protect sync, never change a frame without saying so, and make the default settings safe for someone who has never opened a timing dialog.

## The signal path

| Stage | Detail |
|---|---|
| Devices | I-O DATA GV-USB2, ATI TV Wonder 600 USB |
| Interface | DirectShow capture pin, YUY2, 720x480 at 30000/1001 (720x576 at 25 for PAL and SECAM since 0.10) |
| Split | Microsoft's Smart Tee, where the device has no separate preview pin |
| Codec | HuffYUV, independent implementation, no installed codec needed to record |
| Sound | 48 kHz, 16-bit stereo PCM |
| Program | C#, .NET 3.5, so that plain Windows 7 can run it |

**Is that a direct capture, or a recording of the preview?** It is direct. Three checks:

1. Microsoft documents the Smart Tee as splitting a stream without copying or altering it.
2. The preview side of a Smart Tee strips the time stamps. Our reports say "timed by the device", so the stamps were still there.
3. We sent 90 frames of real tape through a Smart Tee on a Windows 11 PC. Every byte came out identical.

The HuffYUV output was decoded with FFmpeg and with the original HuffYUV codec, and was bit-for-bit identical to the input.

## The sync engine

By default **the recorded sound is the ruler**. It is never resampled. The picture is fitted to it by repeating or dropping whole frames. The sound is touched in only three ways: it is trimmed to start with the first frame, moved by a fixed amount for a device known to be late, and filled with silence if the device stops sending it.

The rules, from the source:

- Each frame is held until 30 more have arrived, about one second. That is how a *late* frame is told apart from a *lost* one.
- For each frame the engine computes its timing error in frames, against the sound clock. It compares that with the median error of the last 30 frames written, and with the median of the 10 newest frames in the queue.
- **Gap:** the frame is at least 0.5 frames late *and* the newest frames are still at least 0.6 late. A delay that recovers does not count.
- **Extra frame:** the mirror image, -0.5 and -0.6.
- **Drift:** both medians have reached 0.75 of a frame. One frame is inserted or dropped.
- **Timing jump:** a lasting step smaller than a whole frame. It is logged but nothing is changed.

A gap that qualifies is then checked against the picture, because a timing gap does not prove a picture is missing.

### The movement check

If a frame really was lost, moving objects travel two steps across the gap instead of one. The check:

1. Averages blocks of 10x6 pixels, on each field separately, which suppresses tape noise.
2. Measures change in the tenth of the picture that moves most.
3. Compares the change across the gap with nearby one-frame and two-frame changes.
4. Answers *lost*, *timing correction only*, or *cannot tell*. It refuses to answer when little is moving or the scene cuts.

Fields are judged separately because film shown on NTSC television repeats a field every fifth frame, which can hide a loss in that field.

### The repeat check

A device or driver could hide a loss by sending the previous frame again with a normal time stamp. Real tape noise makes two identical frames very unlikely, so every frame is compared with the one before, all 691,200 bytes of it in NTSC. Exact matches are logged as "repeated by the device". Blank screens are ignored.

## The tapes and captures

Four tapes were analysed in detail, through nine captures. Together they come to about 9 hours 52 minutes of video, of which 8 hours 38 minutes was recorded with this app. The short live clap tests are described separately below.

| Capture | Device | Program | Length | Inserted | Dropped |
|---|---|---|---|---|---|
| TV episode, SLP, first capture | GV-USB2 | early version | 20:40 | 11 | 0 |
| TV episode, SLP, second capture | GV-USB2 | 0.5 | 37:03 | 11 | 0 |
| Wedding | GV-USB2 | 0.6 | 22:10 | 115 | 0 |
| Wedding | GV-USB2 | VirtualDub | 54:30 | 4 | 0 |
| Wedding | GV-USB2 | 0.7.2 | 40:02 | 4 | 0 |
| Wedding | ATI 600 | 0.7.3 | 16:47 | 10 | 0 |
| Off-air tape, EP | ATI 600 | 0.7.4 | 6:00:00 | 74 | 10 |
| Documentary | GV-USB2 | 0.9 | 20:53 | 0 | 0 |
| Documentary | GV-USB2 | VirtualDub | 20:16 | not noted | not noted |

VirtualDub's figures for the wedding tape are the ones on its screen. A few other tapes were played during early tests, but were not measured, so they are not counted.

## The hunt for undocumented lost frames

This was the central question: could frames go missing without the log saying so? There is no single test for that, so we used six.

### 1. Does the log match the file?

We used the app's own insertions as a known answer. The first SLP capture has 37,153 frames, and its log listed 11 inserted copies. The app's repeat detector found those 11, at those frame numbers, and no others. FFmpeg, run separately, found the same 11. The app's scan of the second capture's 66,609 frames also found exactly its 11 logged copies.

I also spot-checked logged frames by eye in VirtualDub.

### 2. Did the device make hidden repeats?

An answer of zero could simply mean a broken detector. The known copies above show that it was not broken. The GV-USB2 made **no exact repeats** in either SLP capture.

Near copies are harder. We planted fakes in the real footage and measured them with FFmpeg, one field at a time:

| Planted fake | Found |
|---|---|
| Near copies, single repeated fields and light blends | 360 of 360, no false alarms |
| 50/50 blends of neighbouring frames | 43 of 60 |

The first SLP capture showed no sign of near copies made by the device. Some fields were flagged, but apart from the first ten frames they followed the regular film cadence. An even blend is this method's weak spot.

### 3. Does the picture agree with the timing?

Version 0.5 reported 10 frames "found missing" in the 37-minute capture. I looked at frames 9951 and 22228. Both were repeats, as logged, but the movement *after* them did not jump by two frames.

Measurement agreed with my eyes. **No picture had been lost there.** The app had assumed a gap meant a loss, when the clocks had only drifted apart. The "10 missing" was too high, and the movement check was written because of it. Of the six corrections after the first three seconds, two were shown to be harmless, four could not be judged, and none was a confirmed loss.

We then tested the new check at 288 places in the two captures, removing a real frame at half of them:

| | Result |
|---|---|
| Real losses called harmless | 0 of 144 |
| Harmless places called lost | 3 of 144 |
| Cannot tell | a little over half |

The high "cannot tell" rate is deliberate.

### 4. Do two programs agree on the same tape?

We lined up the 0.7.2 and VirtualDub captures of the wedding tape by picture content and compared the whole 40 minutes. They stayed lined up from the first tape picture to the end, with one exception: near 8:41 VirtualDub was one frame short. It had one jumbled frame where this app had two clean ones, and its screen showed 0 dropped.

### 5. Do two devices agree?

One capture against another cannot say which is wrong, so the ATI 600 was the tie-breaker. After the first few seconds, the ATI and GV-USB2 captures matched **frame for frame to the end of the 16:47 recording**. At 8:41 the ATI agreed with the GV-USB2.

This is one frame on one tape. It shows that a VirtualDub count of 0 is not proof of zero losses. It does not show that VirtualDub is less accurate in general.

### 6. Does the clock drift stay straight?

This is the strongest test, and it needs only one long capture. Two free-running clocks drift apart at a nearly constant rate. If a frame vanishes without being logged, the error jumps by a whole frame and leaves the line.

In the six-hour capture, the ATI drifted by one frame every 20.3 minutes, or 27.4 parts per million. These are the intervals between corrections in the undisturbed part of the tape:

| Interval, minutes into the tape | Departure from steady drift, in frames |
|---|---|
| 127.5 to 137.4 | -0.02 |
| 137.4 to 157.3 | -0.01 |
| 157.3 to 177.6 | 0.00 |
| 177.6 to 198.1 | 0.01 |
| 198.1 to 218.5 | 0.00 |
| 218.5 to 238.9 | 0.00 |
| 238.9 to 259.3 | 0.01 |

From 2:17 to 4:19 that is roughly 219,000 frames. One unlogged loss would have shown up as 1.00.

Two caveats. The drift rate was taken from this same stretch, so the evidence is the *straightness* of the line, not the rate. And a lost frame plus an extra frame in the same interval would cancel out, though that is unlikely.

**The rest of that tape did not pass as cleanly.** Three stretches held about 3, 3 and 2 to 3 frames of timing shift that the 0.7.4 report did not explain:

- Five insertions were blamed on clock drift, but came about half a second after someone had changed channels while recording in 1995. A channel change moves the timing by part of a frame, and the parts add up.
- The other shifts are probably also from channel changes and joins between recordings. We did not trace each one.
- The ATI's driver reported 17 drops that we could not match to particular frames.

Sync held, because the engine had followed the shifts. It just had not named them. Since 0.8, the report lists them as "Small timing jump".

## What six hours looked like

- 74 frames inserted and 10 dropped. 67 of the insertions fell between 0:46 and 1:23, at joins between recordings. At all seven joins we viewed, there was static or a torn picture on the tape itself.
- All 69 inserted frames in the stretches we examined were exact copies, as logged, with no unlogged copies there.
- No frames were lost to a busy PC. The longest wait for the drive was 0.1 seconds.
- Lip sync was still good at the end, judged by eye. Uncorrected, the drift alone would have reached about 0.6 seconds.

### Drift is not one number per device

| Capture | Correction | Rate |
|---|---|---|
| ATI 600, six-hour tape | Drops | One every 20.3 min (27 ppm) |
| GV-USB2, SLP tape | Inserts | About one every 6.8 min (about 80 ppm) |
| GV-USB2, wedding tape | Insert | One in 40 min |

The VCR and the tape set the pace of the picture, and the capture device sets the pace of the sound. The same GV-USB2 behaved quite differently on two tapes.

## What we got wrong

| Version | What the tests exposed | Fix |
|---|---|---|
| 0.5 | Counted timing gaps as lost frames | Movement check (0.6) |
| 0.6 | Lost 114 frames, almost 4 seconds of real footage, when the drive stopped accepting data | Memory buffer raised from about 3 seconds of video to about 30 (0.7.2) |
| 0.6 | GV-USB2 sound 65 to 95 ms late, while the report said "in sync" | Fixed 80 ms correction for that device (0.7.2) |
| 0.7.2 to 0.10 | That correction was about 25 ms too small | Raised to 105 ms after two clap tests (0.10.1) |
| 0.7.2 | Could not open the ATI's sound at all | Several connection methods tried in turn (0.7.3) |
| 0.7.3 | ATI sound about 45 ms early | Start-up delay measured and allowed for (0.7.4) |
| 0.7.4 | Blamed channel changes on clock drift | Timing jumps named and listed (0.8) |
| 0.1 to 0.10.2 | Dropped a third of the frames when the PC's own timer ran slow | Another clock, and proof from the sound (0.10.3) |
| Before 0.9 | Called a completely blank recording "good" | Blank recordings are reported as a problem (0.9) |

**The slow PC timer.** This is the worst fault we have found, and it was in every version up to 0.10.2. Three GV-USB2 recordings came back with about a third of their frames dropped: 454 of 1,302 in the first. The sound, the number of frames and the Windows clock all said 43 to 44 seconds had passed. The timer used by the app said 28.

Windows measures the speed of that timer once, at start-up. It had recorded 4,899,394 counts a second, where this 3.2 GHz processor should give about 3,125,000. A 20-second test counted 12.75. A restart cleared it.

The app compared the device's time stamps with that timer, decided the device was wrong, and dropped "extra" frames to match. Version 0.10.3 uses Windows' ordinary clock instead. It also has a second witness that needs no PC clock: if the sound's time stamps advance by the length of the sound, and picture and sound agree, the stamps are kept. In simulation it keeps every stamp with the PC clock at 64%, at 150%, and after a sudden 5-second jump. The frames lost in those three recordings could not be recovered.

**The drive stall.** We stalled the drive on purpose for 7 and for 25 seconds. With the new buffer nothing was lost. With the old size, the 7-second stall lost 86 frames. We suspect the original cause was a sleeping drive, but have not proved it.

**The late GV-USB2 sound.** A constant offset is invisible to any engine that trusts the device's time stamps, because nothing drifts. It only showed up against a second program. After the correction, sound followed the picture at sharp cuts by about 10 to 20 ms, the same as in VirtualDub. That figure came from one tape, and matching VirtualDub turned out to be the wrong target. The clap tests below replaced it.

**The early ATI sound.** The ATI takes about 1.6 seconds to start, so its time stamps ran 1.6 seconds behind the PC clock. The app rejected anything beyond 1.5 seconds and fell back to arrival times, which are less precise. The delay is now measured on the first ten frames and applied equally to picture and sound, so it cannot shift one against the other.

## The clap tests

A fourth tape, a documentary, raised the question again. Against VirtualDub, our sound was 50 ms early at the first minute and 71 ms early at the twentieth. On the wedding tape the two had agreed within about 15 ms. The film's own cuts and movement could not say which program was right, because its sound had been edited separately from the picture.

So we stopped comparing programs with each other. A camcorder was connected live to each capture device, filming a wooden spoon hitting a cutting board. For each hit we took the first sound above 10% of its peak, and the first video field (1/60 of a second) in which the spoon had stopped moving. Impact was taken as the middle of the field before that.

| Device | Program | Test 1 | Test 2 |
|---|---|---|---|
| GV-USB2 | VCG Capture 0.9, 80 ms correction | +27 ms (13 hits) | +25 ms (8 hits) |
| GV-USB2 | VirtualDub | +45 ms (6) | +25 ms (6) |
| GV-USB2 | AmarecTV | -5 ms (6) | -22 ms (8) |
| ATI 600 | VCG Capture 0.9, no correction | not tested | -6 ms (6) |
| ATI 600 | VirtualDub | not tested | +10 ms (6) |
| ATI 600 | AmarecTV | not tested | -37 ms (7), recorded later |

Plus means the sound came after the impact. One frame is 33 ms.

![One hit from each recording in the second test, lined up on the field where the sound starts](clap-test-2.png)

- **Our delay repeated within 2 ms.** VirtualDub's moved by 20 ms and AmarecTV's by 17 ms between tests. That is only two recordings per program, so it is a hint about their behaviour, not a verdict.
- **The GV-USB2 correction was too small.** Without any correction its sound would have been 105 to 107 ms late. Version 0.10.1 uses 105 ms.
- **The ATI 600 needs no correction**, which also confirms the start-up fix in 0.7.4.

Limits: a single landing can be read to about half a field, 8 ms. The camcorder may add a delay of its own, which would move every row by the same amount. The landings were read by eye. A simple automatic detector agreed within about 4 ms in the second test, but was unreliable in the first, where the hand and board also moved. 

**Checking the new setting.** The 105 ms figure was calculated from those recordings, so we filmed it as well. With version 0.10.1 on the GV-USB2, the sound came an average of 1 ms before the impact over 13 hits, with single hits between 9 ms before and 7 ms after. The landings were read by eye from enlarged fields. The automatic detector was not reliable on this recording.

The ATI 600 with AmarecTV recorded no sound in the second test, so it was filmed again about 20 minutes later, from a closer angle. That recording is the last row of the table and is not in the picture. In all three AmarecTV recordings the sound came before the impact, by 5 to 37 ms.

**Why VirtualDub does not show the full 105 ms.** VirtualDub has an option called "Use audio timestamps when available". We expected it to bring the GV-USB2's full delay back, so we turned it on and filmed 34 more hits. The sound came 57 ms after the impact on average (46 to 65), not 105. The source code explains why. When VirtualDub resamples the sound to follow the picture and "Audio latency" is on Automatic, it compares the time stamps with when the sound actually arrives and subtracts the difference, so a constant delay cancels out. That does not explain the 25 to 57 ms that remains. We do not know where that comes from.

## The ATI 600 records louder

The clap tests also showed the ATI 600 reaching full scale in all three programs, while similar hits peaked at about 60% on the GV-USB2. Those were different hits, so we measured the level on the wedding tape, which both devices had captured with this app.

We lined up the same five minutes from each capture and compared them in 5-second windows. In 58 of the 59 windows the two matched closely enough to compare.

| | GV-USB2 | ATI 600 |
|---|---|---|
| Level | Reference | 7.7 dB higher (2.4 times) |
| Highest peak | 56% of full scale | 100% |
| Sample values at full scale | 0 | 998 |

The difference stayed between 7.6 and 7.7 dB throughout, so it is a fixed gain difference, not something on the tape. The ATI clipped the loudest peaks. With the same gain, the GV-USB2's highest peak would have been about 35% over the limit.

Clipping cannot be fully undone, and in this setup the ATI's sound comes from the capture device itself, where we expect Windows to offer no recording volume. For a loud tape, lower the level between the VCR and the ATI, or use the GV-USB2.

Limits: this is one tape and one unit of each device. We first suspected the GV-USB2's recording volume in Windows, but on this PC Windows has none for it.

## How this compares with VirtualDub

We read the capture resync code in public copies of VirtualDub 1.9.1 and 1.10.4. We could not find the exact 1.9.11 source, but it falls between those two, and the sync code is the same in both.

**VirtualDub also infers losses from timing.** For each frame it computes the time stamp multiplied by the frame rate, minus the number of frames written. Then:

- below **-0.75**, the frame is dropped
- above **+0.75**, frames are inserted, up to a limit that defaults to 10

It does not look at the picture. Its Dropped and Inserted counters therefore count its *own corrections*, not frames proven lost on the way in.

| | VirtualDub | VCG Capture, default |
|---|---|---|
| Evidence for a loss | Time stamps | Time stamps, then movement in the picture |
| Decides from | The current frame, with smoothing if timing correction is on | About one second of look-ahead |
| Thresholds | 0.75 of a frame | 0.5 and 0.6 for a gap, 0.75 for drift |
| Slow drift | Resamples the sound (default) | Inserts or drops one frame |
| Inserted frame | Empty placeholder | Real copy of the frame before |
| Repeats from the device | Not checked in the code we read | Exact copies logged |
| Record of events | Live counters; placeholders can be found in the file | Saved list with time, frame and cause |
| Track record | Many years, many devices | Days, two devices |

**Neither way of handling drift is free.** Resampling keeps every frame and changes the sound's speed very slightly. Our default leaves the sound alone and changes a few frames an hour. In our comparison, VirtualDub's sound wandered by up to about 40 ms against both of our captures, while those two agreed with each other within 1 ms over 21 minutes. That is consistent with resampling, but we did not confirm the cause.

Since 0.8, the expert page offers VirtualDub's approach too, including resampling and "Correct video timing". It passes all 48 combinations of settings in simulation. **Sound resampling has not been measured on a real tape.**

## PAL and SECAM

Version 0.10 adds 720x576 at 25 frames a second. The sync engine works in frames, so its thresholds are the same. In time they are a little longer: half a frame is 20 ms instead of 16.7 ms.

The fault simulations were rerun in PAL, and every planted loss was found. A PAL file decoded with FFmpeg was byte-identical to its source. The 60 NTSC comparison tapes still give the same result as 0.9.

**No PAL or SECAM tape or device has been tried.** Forum users report that both the [GV-USB2](https://forum.videohelp.com/showthread.php?p=2801569) and the [ATI 600](https://www.digitalfaq.com/forum/video-capture/6539-tv-wonder-600-a-print.html) can capture PAL. We read those reports only as search summaries. One of them says the ATI driver offers PAL only after the frame size is set to 720x576, so the app tries again in that order if PAL is refused at first.

## What no capture program can tell you

If the hardware loses a frame and hides it with continuous time stamps, no jump in movement and no exact copy, this app will not see it on the spot. VirtualDub and AmarecTV receive the same data from the same driver, so I would expect the same limit there. Over a long, clean tape the drift line would reveal it. On a short or badly spliced one it might not.

A frame TBC still matters. Software can account for bad timing. It cannot repair it.

## How much to trust each line of the report

| Report line | Confidence | Why |
|---|---|---|
| Frames inserted | Very high | The app does it, and two files were checked frame by frame |
| Frames dropped | High | Logged as it happens; 10 seen on a real tape |
| Repeated by the device | High for exact copies | Found every known copy; altered copies escape |
| Lost or possibly lost | Moderate | Inferred. Treat it as a likely maximum |
| Sound delay | Device-specific | A constant offset cannot be detected from a tape capture. Measured with clap tests for the two tested devices |

## Automated testing

Every version runs against simulated tapes with known faults: lost frames, clock drift, jitter, signal loss, late packets, stalled drives and frozen pictures. An early hour-long simulation had a worst sync error of 27 ms, less than one frame. When the engine was extended in 0.8, the default mode was compared with 0.7.4 on 60 simulated tapes and gave identical picture and sound decisions. Versions 0.9 and 0.10 were compared with 0.8.3 in the same way, with the same result.

Simulations catch regressions. Every bug in the table above except the blank recording was found with a real capture.

## Version history

| Version | Main change |
|---|---|
| 0.1 | Capture, HuffYUV writer, sync engine, event log |
| 0.2 | Histogram and 30-second brightness and contrast check |
| 0.3 | Combine two or three captures of one tape (experimental) |
| 0.4 | Combine in its own window; restore missing frames only |
| 0.5 | Detects frames repeated by the device |
| 0.6 | Movement check before calling a frame lost |
| 0.7 | New capture screen |
| 0.7.2 | Large buffer, drive kept awake, GV-USB2 sound correction |
| 0.7.3 | ATI 600 sound |
| 0.7.4 | Start-up delay measured |
| 0.8 | Expert sync settings, sound resampling, timing jumps |
| 0.9 | New name, six-step wizard, blank-recording warning |
| 0.10 | PAL and SECAM, recording volume control |
| 0.10.1 | GV-USB2 sound correction raised from 80 to 105 ms |
| 0.10.2 | Another search for the recording volume, version in the title bar, About page |
| 0.10.3 | No longer relies on the PC's fast timer; keeps time stamps that prove themselves; warns about a wrong timer |

## Still to prove

- The 105 ms GV-USB2 correction on a second unit. One recording has confirmed it on ours.
- The protection against a wrong PC timer, on a PC that has the fault. So far it is simulated.
- The recording volume slider with a real device. It has nothing to control with the GV-USB2 or ATI 600 on our PC: the first is not listed as a recording device in Windows, and the second's sound comes from the capture device itself.
- Sound resampling on a real tape, ideally through a frame TBC.
- The six-hour tape's disturbed stretches, by capturing them again with the other device and comparing frame by frame.
- PAL and SECAM on a real device, including the field order.
- Any device other than the two tested.

## Try to break it

The most useful report is a capture of the same tape made twice, with this app and with VirtualDub, together with the `_report.html` and `_frames.csv` files. If the two disagree, that frame is worth looking at.
