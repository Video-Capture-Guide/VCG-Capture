## VCG Capture 0.10.3, test version

Records VHS, Hi8 and other analog tapes from a USB capture device to a lossless
file, and logs every frame it inserts or drops.

**This is a test version.** It has been used with two devices, the I-O DATA
GV-USB2 and the ATI TV Wonder 600 USB, on one Windows 7 PC with NTSC tapes.
Make a short recording and check it before you trust it with a tape that matters.

**New in 0.10.3: please do not use an older version**

- **Fixed: good frames dropped when the PC's own timer was wrong.** Windows
  measures the speed of one of its timers when the PC starts, and can get it
  wrong. On our PC it ran at 64%, and the app dropped about a third of the
  frames. The app now uses a different clock, and keeps the device's time stamps
  when picture and sound show that they are right. This is tested with a
  simulated slow timer.
- The app checks that timer and warns you before you record, because other
  capture programs may be affected. Restarting the PC cleared it for us.
- The report no longer blames the VCR when the fault is in the timing.

**Not yet proven on real equipment:** PAL and SECAM, stretching the sound to
match the picture, and combining several captures of one tape. These have only
been tested with simulated tapes. The sound level slider is not available with
the GV-USB2 or the ATI TV Wonder 600 USB; the meter works with both.

### Which file do I want?

- **VCGCapture-Setup.exe** installs the app for your Windows account.
- **The portable zip** runs from any folder. Keep the `.config` file beside the
  exe.

Install your capture device's own driver first. The files are not digitally
signed, so Windows may warn you the first time.

Reports are welcome under Issues, especially the same tape captured with this
app and with VirtualDub. Please remove anything private from a report first.
