# LocalConverter

<img src="branding/LocalConverter-logo.png" alt="LocalConverter logo" width="700">

**Current development version: 0.10.0.** A local Windows x64 installer candidate has been built; no 0.10.0 release has been published. See the [manual test list](docs/test-plan-0.10.0.md) before approving a release.

An offline Windows x64 application that converts JPG, PNG, WEBP, BMP, static GIF, TIFF, and AVIF images to supported image formats; converts DOCX, ODT, RTF, DOC, and TXT between text-document formats or to PDF; extracts text from PDFs to TXT, DOCX, ODT, or RTF; exports PPTX, ODP, XLSX, and ODS to PDF; and converts audio from MP4, AVI, MOV, M4V, MKV, WEBM, WMV, M4A, AAC, WAV, FLAC, and OGG to MP3. Add files in the app, drag and drop them, or use the conversion command from File Explorer's context menu. The app, Explorer command, and installer use the Windows display language when it is English or Spanish; other languages fall back to English.

Opening the app normally shows two areas: file conversion and offline PDF tools. The PDF area can merge, split, extract, delete and reorder pages; rotate, crop and number pages; add a watermark; protect and unlock PDFs; compress with or without image recompression; export pages to JPG/PNG; and combine JPG/PNG images into a PDF. Page tools accept thumbnails or page ranges. Results are saved to a destination chosen for each operation, while input files remain intact.

## Usage

1. Build the Windows x64 installer using `scripts/build-installer.ps1` and install it from `artifacts/installer/`. Earlier milestones offer source code only.
2. Open LocalConverter and choose **Convert files** or **PDF tools**. You can switch areas or return to this screen from either workspace.
3. For file conversion, add files or drag them into the app. Choose image, document, and video/audio defaults at the bottom. Each image or document can inherit its category default or choose its own output format in its row; the row choice takes precedence. Video and audio rows start with MP3 selected. Click the conversion button. Each active row shows a fixed progress bar and percentage: video/audio uses FFmpeg's processed time, PDFs advance by pages, and images/documents report completed processing stages. A document engine may stay at one percentage while it works because LibreOffice does not expose continuous progress. Each result is saved beside its source file. If the destination name already exists, the app adds `(1)`, `(2)`, and so on.
4. Alternatively, right-click a supported file in File Explorer and hover over **Convert to** (shown in your Windows display language). Image targets are JPG, PNG, WEBP, BMP, TIFF, and AVIF; document targets include PDF, DOCX, ODT, RTF, and TXT as allowed by the selected input; and supported video/audio inputs offer MP3. A PDF shows text-document targets only. Conversion runs in the background without opening the app window. For mixed selections, the chosen target applies to eligible files. If any file fails, a localized error dialog names it.

## PDF tools

PDF to DOCX offers **Editable content** and **Preserve visual layout**. Editable mode reconstructs reading order, text colors and emphasis, real Word lists, bordered tables, and colored boxes when those features can be identified from the PDF. Designed pages can use positioned editable text over their original graphics. This is a fixed-page representation: longer edits may overflow a text box, and Word web editing needs further validation. PDF to ODT/RTF retains the reconstructed rich content. Visual mode places each PDF page as an image in a DOCX page, preserving appearance while making page content non-editable. File Explorer uses editable mode. DOCX to PDF still uses the bundled LibreOffice engine.

The **OCR: searchable PDF** tool recognizes scanned regions locally in Spanish and English while retaining the original PDF pages. Automatic mode preserves digital text; **Recognize the full page** also analyzes vector-only pages. Scanned pages can also be converted to editable DOCX or extracted to text after OCR; accuracy depends on scan quality. Language data is bundled, so conversion does not need Internet access.

Choose a tool card, then add PDF files or JPG/PNG images using the file picker or drag and drop. The focused workspace shows the input files, page previews, and options for the selected tool. Available tools:

- **Organize:** merge PDFs in file order; split into one PDF per page or per range; extract, delete, or reorder pages.
- **Edit:** rotate or crop pages, add page numbers, or add a text watermark.
- **Optimize and secure:** compress without image recompression or reduce images; add or remove a password.
- **Convert:** export PDF pages as JPG or PNG, or combine JPG/PNG images into a PDF.

For page tools, click thumbnails or enter page numbers and ranges such as `1,3,5-8`. Shift-click selects a continuous span; buttons select all, none, odd, or even pages. Drag thumbnails to reorder pages. When splitting by ranges, enter the start and end of each range or click two thumbnails to set its boundaries. Choose the output file or folder before running a tool. The app warns before modifying a PDF that may contain digital signatures, asks for a password when needed, and keeps the input files intact. Reducing images can lower their quality, and neither compression mode guarantees a smaller file.

Source files are never changed. Animated and multi-page images are rejected in this version. Static GIF files can be used as inputs but GIF is not an output format. Advanced image options control quality, WEBP/AVIF lossless output, metadata, PNG/TIFF depth and the JPG background. The Q16 image engine can retain 16-bit precision for PNG and TIFF; 8-bit outputs warn when precision is reduced. Transparent images get a white background by default when converted to JPG. Scanned PDF pages are recognized locally before text extraction or editable DOCX conversion; complex page layouts may change. Media-to-MP3 uses the first audio track; files without audio are rejected. MP3 is encoded at a high-quality variable bitrate setting, so audio is re-encoded rather than copied bit-for-bit. Conversion runs on your computer and does not need an internet connection. Document-to-PDF layout may vary depending on the fonts installed on the computer; spreadsheet page layout should be checked before sharing.

The supported routes are defined in [`conversion-formats.txt`](conversion-formats.txt). The app embeds this catalog, and the native Explorer command reads the copy installed beside the app.

## Version history

The commits and source-only milestones from 0.1.0 to 0.9.0 reconstruct the functional development of LocalConverter. Their commit dates are the dates of this repository migration, rather than the dates of the original development work. Version 0.10.0 is a candidate pending manual validation.

See [CHANGELOG.md](CHANGELOG.md) for the changes in each version.

## Brand assets

The document-and-arrow logo is available as a [transparent wordmark](branding/LocalConverter-logo.png), a [square symbol](branding/LocalConverter-symbol.png), and an [editable SVG](branding/LocalConverter-symbol.svg). The symbol is used for the app icon and window header. On Windows, `python scripts/generate-brand-assets.py` regenerates the PNG and ICO files; it requires Pillow.

## Build

Development requirements: .NET 10 SDK, Visual Studio Build Tools with x64 C++, Windows SDK, and Inno Setup 6. From PowerShell:

```powershell
./scripts/build-installer.ps1
```

The script publishes the app with the .NET runtime included, compiles the Explorer extension, downloads LibreOffice Portable 26.2.4, a pinned FFmpeg LGPL shared build, qpdf 12.4.2, and Spanish/English OCR models, verifies their SHA256 hashes, copies the engines into private app directories, and creates the installer. Downloads happen **at build time**, not during installation or conversion. The engine packages are not stored in Git. The finished installer is placed in `artifacts/installer/`.

To run the tests:

```powershell
./scripts/prepare-pdf-engine.ps1
./scripts/prepare-ocr-engine.ps1 -Stage (Join-Path (Get-Location) 'artifacts\stage')
$env:LOCALCONVERTER_SOFFICE = "$env:LOCALAPPDATA\LocalConverterBuild\LibreOfficeExtracted\App\libreoffice\program\soffice.com"
$env:LOCALCONVERTER_FFMPEG = "$env:LOCALAPPDATA\LocalConverterBuild\ffmpeg-n9.0.2-28-g669f5ab083-win64-lgpl-shared-9.0\bin\ffmpeg.exe"
$env:LOCALCONVERTER_TESSERACT = (Resolve-Path './artifacts/stage/engine/tesseract/tesseract.exe').Path
$env:LOCALCONVERTER_TESSDATA = (Resolve-Path './artifacts/stage/engine/tesseract/tessdata').Path
dotnet test LocalConverter.slnx --configuration Release
./scripts/test-shell.ps1
```

The document, media and OCR conversion tests run when their environment variables point to local copies of the engines. PDF operation tests use the qpdf binary prepared by `prepare-pdf-engine.ps1`. The Windows UI tests cover the start screen, PDF navigation, and conversion outputs. `test-shell.ps1` loads the Explorer extension directly, checks the submenu (including PDF and MP4 input), and verifies a background image conversion without changing Explorer registration.

The PDF-to-DOCX layout tests generate local reference PDFs covering numbered and nested lists, mixed color and font styles, bordered and sparse tables, two-column reading order, colored boxes, illustrations, multiple pages, blank pages, page rotation, oversized pages, decorative shapes, and a scanned page. Set `LOCALCONVERTER_LAYOUT_QA_DIR` to an output directory when running those tests to retain the source PDFs and converted DOCX files for visual comparison. The tests also validate the generated WordprocessingML structure.

## Windows integration

On Windows 10 and 11, the installer registers a per-user COM command for every input extension in the conversion catalog. On Windows 11, the command is available through **Show more options** in Explorer. The installer no longer creates or trusts a development certificate; during an upgrade it removes the older development package and certificate when present. A future main-menu integration would require a trusted signing certificate. The installer uses a versioned Explorer extension and does not close or restart File Explorer during installation.

The shell extension only receives the selected files and starts a background conversion process. All conversion happens outside the Explorer process. The Explorer integration still needs testing on Windows 11; the development machine runs Windows 10.

## Dependencies and licenses

- [Magick.NET](https://github.com/dlemstra/Magick.NET), Apache-2.0.
- [PdfPig](https://github.com/UglyToad/PdfPig), Apache-2.0, for text extraction from PDFs.
- [qpdf](https://github.com/qpdf/qpdf), Apache-2.0, for PDF structure, encryption, and compression. The installer bundles a pinned Windows build.
- [PDFsharp 6.2.4](https://www.nuget.org/packages/PDFsharp/6.2.4), MIT, for PDF creation and page drawing. This version is pinned because later releases changed licensing.
- [PDFtoImage](https://github.com/sungaila/PDFtoImage), MIT, with PDFium and SkiaSharp, for thumbnails and page image export.
- [Open XML SDK](https://github.com/dotnet/Open-XML-SDK), MIT, for DOCX generation.
- [TesseractOCR](https://github.com/Sicos1977/TesseractOCR) and [Tesseract](https://github.com/tesseract-ocr/tesseract), Apache-2.0, for local OCR; bundled Leptonica uses a BSD-style license.
- [LibreOffice Portable](https://www.libreoffice.org/download-other/), distributed by PortableApps.com with permission from The Document Foundation. Its private directory includes `license.txt`, `LICENSE.html`, and `NOTICE`.
- [FFmpeg LGPL shared build](https://github.com/BtbN/FFmpeg-Builds/releases/tag/autobuild-2026-10-19-13-06), including libmp3lame. The installer includes the build's `LICENSE.txt` and `SOURCE.txt` with the exact build, source revision, and checksum. See [FFmpeg's license guidance](https://ffmpeg.org/legal.html).
- [Inno Setup](https://jrsoftware.org/isinfo.php), used to build the installer.

Your documents and images are not sent to external services.
