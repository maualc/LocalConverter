# LocalConverter

<img src="branding/LocalConverter-logo.png" alt="LocalConverter logo" width="700">

LocalConverter converts files and edits PDFs offline on Windows 10 and 11 (x64). The installer includes the runtime and conversion engines. The app follows the Windows display language by default and lets you switch between the system language, English, and Spanish; the Explorer command and installer also support English and Spanish.

**Version 0.11.1** · Build the Windows x64 installer with `./scripts/build-installer.ps1` or check [Releases](https://github.com/maualc/LocalConverter/releases).

<p align="center">
  <img src="assets/screenshots/home.png" alt="LocalConverter start screen with Convert files and PDF tools" width="760">
</p>

## Supported conversions

| Input | Available outputs |
| --- | --- |
| JPG, JPEG, PNG, WEBP, BMP, static GIF, TIF, TIFF, AVIF, HEIC, HEIF, JXL, SVG, ICO | JPG, PNG, WEBP, BMP, TIFF, AVIF, JXL, ICO |
| DOCX, ODT, RTF, DOC, TXT | PDF, DOCX, ODT, RTF, TXT |
| PDF | TXT, DOCX, ODT, RTF |
| PowerPoint (PPTX), Impress (ODP), Excel (XLSX), Calc (ODS) | PDF |
| MP4, AVI, MOV, M4V, MKV, WEBM, WMV | MP4, WEBM, MKV, animated GIF, or audio in MP3, WAV, FLAC, M4A, OGG |
| MP3, M4A, AAC, WAV, FLAC, OGG, OPUS, WMA | MP3, WAV, FLAC, M4A, OGG |

The [conversion catalog](conversion-formats.txt) lists the exact targets for each of the 39 input extensions. Output choices depend on the input. Excel and Calc sheets export directly to PDF.

## Convert files

<p align="center">
  <img src="assets/screenshots/convert-files.png" alt="LocalConverter batch file conversion window showing parallel progress and per-file format selection" width="820">
</p>

1. Open **Convert files** and add files or drag them into the window.
2. Set a default format for each category or pick a format in the file's row. The individual choice takes priority.
3. Use **Output** to select a shared destination, or save each result beside its source. Existing filenames are preserved by adding `(1)`, `(2)`, and so on to the new output.
4. Select **Convert files**. The app runs multiple conversions in parallel, shows progress per row, and saves your defaults and output folder for the next session. LibreOffice conversions report processing stages.

In File Explorer, right-click supported files and choose **Convert to**. The command displays eligible formats and converts eligible files in the background. On Windows 11 it appears under **Show more options**.

Advanced image options cover quality, lossless encoding for supported formats, metadata, PNG/TIFF color depth, and the background used when converting transparency to JPG. Still-image conversion accepts one frame or page. A video can produce an animated GIF. Audio extraction uses the first audio track and requires a source with audio.

### PDF to Word

- **Editable content** reconstructs reading order, text formatting, lists, and recognizable tables. Complex designs can use editable text boxes over background graphics. Borderless tables and scans may need manual adjustment. This is the mode used by File Explorer.
- **Preserve visual layout** places each PDF page into Word as an image. Choose this mode when page appearance takes priority over editing text.

PDF to ODT and RTF use the editable reconstruction. Scanned pages can be recognized locally.

## PDF tools

<p align="center">
  <img src="assets/screenshots/pdf-tools.png" alt="LocalConverter PDF tools catalog with 15 offline operations" width="820">
</p>

Choose an operation and add files. Use the previews or page ranges such as `1,3,5-8` to select pages, then choose a destination.

<p align="center">
  <img src="assets/screenshots/pdf-workspace.png" alt="LocalConverter PDF workspace showing page thumbnails and selection controls" width="820">
</p>

- **Organize pages.** Merge in file order, split by page or range, extract, delete, or reorder pages.
- **Edit pages.** Rotate, crop, number, or add a text watermark.
- **Compress and protect.** Compress with or without image recompression, add a password, or unlock with the current password. Compression results depend on the source, and image recompression can reduce quality.
- **Convert pages.** Export to JPG or PNG, or build a PDF from images in JPG, PNG, WEBP, BMP, static GIF, TIFF, AVIF, HEIC, HEIF, or JXL.
- **Make searchable with OCR.** Recognize English and Spanish in image regions, or choose full-page recognition. Results preserve the original page appearance and add a searchable text layer. Review recognized text for errors.

Shift-click selects a range, and buttons select all, none, odd, or even pages. Drag thumbnails to reorder pages. LocalConverter writes new files and warns before an operation that can invalidate PDF signatures.

### Known issues in 0.11.1

- Some PDFs can fail with an invalid XML character during editable DOCX, ODT, or RTF conversion. For DOCX, retry with **Preserve visual layout**.
- In testing, concurrent HEIF exports to AVIF, TIFF, and WEBP sometimes stalled. The same files converted when run individually.

## Brand assets

The document-and-arrow logo is available as a [transparent wordmark](branding/LocalConverter-logo.png), a [square symbol](branding/LocalConverter-symbol.png), and an [editable SVG](branding/LocalConverter-symbol.svg). The symbol is used for the app icon and window header. On Windows, `python scripts/generate-brand-assets.py` regenerates the PNG and ICO files; it requires Pillow.

## Build

Development requirements: .NET 10 SDK, Visual Studio Build Tools with x64 C++, Windows SDK, and Inno Setup 6. From PowerShell:

```powershell
./scripts/build-installer.ps1
```

The script publishes the app with the .NET runtime included, compiles the Explorer extension, downloads LibreOffice Portable 26.2.4, a pinned FFmpeg LGPL shared build, qpdf 12.4.2, and Spanish/English OCR models, verifies their SHA256 hashes, copies the engines into a freshly cleaned `artifacts/installer-stage/`, and creates the installer. `packaging/version.txt` supplies the installer and Explorer DLL version. Downloads happen **at build time**, not during installation or conversion. The engine packages are not stored in Git. The finished installer is placed in `artifacts/installer/`.

To run the tests with all prepared engines:

```powershell
./scripts/test-all.ps1 -Strict
```

The strict runner requires the prepared engines in `artifacts/stage/engine`, executes the .NET suites and the Explorer smoke test, and fails if an engine is missing. For a quick performance sample run `./scripts/benchmark-conversions.ps1`; add `-DigitalOnly` for 10-, 100- and 500-page digital PDFs, or `-Full` to include scanned PDFs and image sizes through 8192 pixels. Every mode includes a 10,000-page selection. The benchmark warms each case and records three runs in `artifacts/benchmark-results.json`. Full OCR benchmarks can take a long time. The Windows UI tests cover the start screen, PDF navigation, and conversion outputs. `test-shell.ps1` loads the Explorer extension directly, checks the submenu (including PDF and MP4 input), and verifies a background image conversion without changing Explorer registration.

The PDF-to-DOCX layout tests generate local reference PDFs covering numbered and nested lists, mixed color and font styles, bordered and sparse tables, two-column reading order, colored boxes, illustrations, multiple pages, blank pages, page rotation, oversized pages, decorative shapes, and a scanned page. Set `LOCALCONVERTER_LAYOUT_QA_DIR` to an output directory when running those tests to retain the source PDFs and converted DOCX files for visual comparison. The tests also validate the generated WordprocessingML structure.

## Windows integration

On Windows 10 and 11, the installer registers a per-user COM command for every input extension in the conversion catalog. On Windows 11, the command is available through **Show more options** in Explorer. The installer no longer creates or trusts a development certificate; during an upgrade it removes the older development package and certificate when present. A future main-menu integration would require a trusted signing certificate. The installer uses a versioned Explorer extension and does not close or restart File Explorer during installation.

The shell extension only receives the selected files and starts a background conversion process. All conversion happens outside the Explorer process. The Explorer integration still needs testing on Windows 11; the development machine runs Windows 10.

## License

LocalConverter is released under the [MIT License](LICENSE). Bundled engines and libraries keep their own licenses, listed below and in `THIRD-PARTY-NOTICES.txt`.

## Dependencies and licenses

- [NetVips](https://github.com/kleisauke/net-vips) and [libvips](https://github.com/libvips/libvips) for image processing, with [Magick.NET](https://github.com/dlemstra/Magick.NET) as a fallback.
- [PdfPig](https://github.com/UglyToad/PdfPig), Apache-2.0, for text extraction from PDFs.
- [qpdf](https://github.com/qpdf/qpdf), Apache-2.0, for PDF structure, encryption, and compression. The installer bundles a pinned Windows build.
- [PDFsharp 6.2.4](https://www.nuget.org/packages/PDFsharp/6.2.4), MIT, for PDF creation and page drawing. This version is pinned because later releases changed licensing.
- [PDFtoImage](https://github.com/sungaila/PDFtoImage), MIT, with PDFium and SkiaSharp, for thumbnails and page image export.
- [Open XML SDK](https://github.com/dotnet/Open-XML-SDK), MIT, for DOCX generation.
- [TesseractOCR](https://github.com/Sicos1977/TesseractOCR) and [Tesseract](https://github.com/tesseract-ocr/tesseract), Apache-2.0, for local OCR; bundled Leptonica uses a BSD-style license.
- [LibreOffice Portable](https://www.libreoffice.org/download-other/), distributed by PortableApps.com with permission from The Document Foundation. Its private directory includes `license.txt`, `LICENSE.html`, and `NOTICE`.
- [FFmpeg LGPL shared build](https://github.com/BtbN/FFmpeg-Builds/releases/tag/autobuild-2026-10-19-13-06), including libmp3lame. The installer includes the build's `LICENSE.txt` and `SOURCE.txt` with the exact build, source revision, and checksum. See [FFmpeg's license guidance](https://ffmpeg.org/legal.html).
- [Inno Setup](https://jrsoftware.org/isinfo.php), used to build the installer.
