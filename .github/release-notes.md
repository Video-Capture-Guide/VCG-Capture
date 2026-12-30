## VCG Capture 0.10.2, first public test version

Records VHS, Hi8 and other analog tapes from a USB capture device to a lossless
file, and logs every frame it inserts or drops.

**This is a test version.** It has been used with two devices, the I-O DATA
GV-USB2 and the ATI TV Wonder 600 USB, on one Windows 7 PC with NTSC tapes.
Make a short recording and check it before you trust it with a tape that matters.

**New in 0.10.2**

- The recording volume for devices such as the GV-USB2 is found in a more
  reliable way. In 0.10.1 the slider was missing. The fix has not been tried
  with a real GV-USB2 yet.
- The version number is in the title bar, and there is an About page.

**Not yet proven on real equipment:** PAL and SECAM, stretching the sound to
match the picture, and combining several captures of one tape. These have only
been tested with simulated tapes.

### Which file do I want?

- **VCGCapture-Setup.exe** installs the app for your Windows account.
- **The portable zip** runs from any folder. Keep the `.config` file beside the
  exe.

Install your capture device's own driver first. The files are not digitally
signed, so Windows may warn you the first time.

Reports are welcome under Issues, especially the same tape captured with this
app and with VirtualDub. Please remove anything private from a report first.
