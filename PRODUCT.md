# LocalConverter

<!-- impeccable:product-schema 1 -->

## Platform

Windows 10 and Windows 11 desktop, x64.

## Stack

.NET 10 WPF application, Magick.NET image conversion, PdfPig text extraction, private LibreOffice Portable document engine, private FFmpeg media engine, native C++ Explorer command, Inno Setup installer.

## Users

People converting their own images and documents on a Windows computer, including from File Explorer.

## Product Purpose

Convert JPG, PNG, WEBP, BMP, static GIF, TIFF, and AVIF images to supported image formats; convert text documents between PDF, DOCX, ODT, RTF, and TXT where supported; export presentations and spreadsheets to PDF; convert supported video and audio files to MP3; and organize PDF pages locally, without uploading files or requiring a network connection while using the app.

## Operating Context

The app accepts files from a picker or drag and drop. A File Explorer right-click submenu shows valid target formats and starts background conversion without opening the app window. Mixed selections use the chosen format for applicable files. Converted files are saved beside their originals, with numbered names on collisions.

Normal startup offers a choice between conversion and PDF tools. The PDF area uses page thumbnails and page ranges, asks where to save each operation, and leaves source files intact.

## Capabilities and Constraints

The current version rejects animated and multi-page images instead of dropping frames or pages silently. Transparent images gain a white background when converted to JPG. Scanned PDF pages can be recognized locally with OCR. Editable PDF to DOCX reconstructs layout approximately, while visual mode preserves page appearance as images. Media-to-MP3 uses the first audio track and rejects files with no audio. The installer includes document and media engines inside the app rather than installing them as separate Windows programs. The initial distribution is for personal use.

The app, Explorer command, and installer follow the Windows display language for English and Spanish. Other display languages use English until translations are added.

## Product Principles

- Keep input files intact.
- Make conversion results and failures clear for each file.
- Keep conversion local and available offline.
