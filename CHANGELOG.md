# Version history

This repository reconstructs LocalConverter's functional milestones. Commit dates record the migration into this repository, not the dates of the original development work. Versions 0.1.0 through 0.9.0 are source-only milestones without attached installers.

## 0.10.0 (candidate)

Improved editable PDF reconstruction for designed pages, including positioned text, graphics, tables and page boundaries. OCR now preserves original pages and supports full-page recognition. Added image quality and precision controls, richer PDF-to-ODT/RTF output, safer cancellation, PDF validation and isolated installer staging. See the [manual test list](docs/test-plan-0.10.0.md). The installer has been compiled and automated tests passed; installation and Word web editing still need manual validation. No GitHub release has been published.

## 0.9.1

Updated dependencies, third-party notices, Windows x64 packaging, and the existing conversion and PDF tools. This milestone includes an installer candidate. Automated tests, Windows 10 installation, and Explorer registration passed; Windows 11 integration and final product approval remain pending.

Installer SHA256: `B7F93F649E6619BEE608533FBF6575C44F75D9B16907E30FFD09C9DA5D2249C6`.

## 0.9.0

Added offline Spanish and English OCR for scanned PDF pages and searchable PDF output. Digital text pages are preserved without OCR.

## 0.8.0

Added PDF-to-DOCX conversion with a visual fidelity mode and an approximately editable mode.

## 0.7.1

Bridged the prior development state into the new version numbering. No new user-facing feature.

## 0.7.0

Added branding and a focused PDF workspace for page organization, editing, security, compression, and image conversion.

## 0.6.0

Added per-file progress and output targets, refined the conversion list, and added UI tests.

## 0.5.0

Added local video and audio conversion to MP3.

## 0.4.0

Added PDF text extraction and improved Explorer upgrades.

## 0.3.0

Expanded offline conversion formats and shared the route catalog with Explorer.

## 0.2.0

Added English and Spanish UI text, Explorer conversion targets, and background conversion.

## 0.1.0

Established the offline image and document converter and corrected Explorer command compilation.
