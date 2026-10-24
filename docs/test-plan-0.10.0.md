# Manual test list for 0.10.0

Use copies of personal files and compare results with 0.9.1 where practical. Mark each item after checking it on the intended Windows installation.

- [ ] **Designed PDF to editable DOCX:** Convert a PDF with cards, columns, a table and graphics. Check page count and placement, select and edit text, and confirm the original graphics remain visible. Also convert a simple text PDF. Long edits may overflow fixed text boxes.
- [ ] **Word web compatibility:** Open the designed DOCX in Word web, edit a positioned text box, save and reopen it. Record whether positions, page count and editability survive. This remains an open compatibility concern.
- [ ] **Scanned and mixed-page OCR:** Create a searchable PDF from a scan mixed with a digital-text page. Search and copy recognized text, compare each page visually with the source, and try **Recognize the full page** on a suitable sample.
- [ ] **Image options:** Convert an image to JPG and WEBP with different quality settings, try lossless WEBP, and convert a 16-bit PNG or TIFF while keeping its depth. Check the precision warning when converting to an 8-bit format.
- [ ] **PDF to ODT/RTF:** Convert a PDF containing lists, styled text and a bordered table. Open the results and check formatting and editability.
- [x] **Cancellation:** Start a long conversion batch, press **Cancel**, and check that it stops without publishing incomplete results. Repeat while closing PDF tools during an operation.
- [ ] **Installer:** Install or upgrade to the 0.10.0 candidate, open the app, convert a file, and check uninstall or upgrade behavior on a suitable test machine.
- [x] **Explorer:** Use the File Explorer right-click conversion command.

Automated validation for the local candidate: 107 core tests, 5 UI tests and the Explorer smoke test passed. The user has completed the cancellation and Explorer menu checks; remaining manual items are pending. Passing automated tests does not mark them complete.
