using System.Diagnostics;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using LocalConverter.Core;
using UglyToad.PdfPig;
using W = DocumentFormat.OpenXml.Wordprocessing;

if (args.Length == 2 && args[0] == "--word-web-probe") return WordWebProbe.Write(args[1]);
if (args.Length == 2 && args[0] == "--word-web-native-probe") return WordWebProbe.WriteNative(args[1]);
if (args.Length == 2 && args[0] == "--word-web-control") return WordWebProbe.WriteControl(args[1]);
if (args.Length != 2) throw new ArgumentException("Usage: FidelityCheck input.pdf empty-output-directory");
var directory = Path.GetFullPath(args[1]);
if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
    throw new IOException("Choose an empty output directory to keep existing evidence intact.");
Directory.CreateDirectory(directory);
var source = Path.Combine(directory, Path.GetFileName(args[0]));
File.Copy(args[0], source, overwrite: false);
var timer = Stopwatch.StartNew();
var result = await ConversionService.ConvertDetailedAsync(source, "docx");
timer.Stop();
using var original = PdfDocument.Open(source);
using var docx = WordprocessingDocument.Open(result.Path, false);
var validationErrors = new OpenXmlValidator().Validate(docx).Select(error => error.Description).ToArray();
var sourceText = string.Concat(original.GetPages().SelectMany(page => page.Letters).Select(letter => letter.Value));
var outputText = string.Concat(docx.MainDocumentPart!.Document!.Descendants<W.Text>().Select(text => text.Text));
static Dictionary<char, int> Histogram(string text) => text.Where(character => !char.IsWhiteSpace(character))
    .GroupBy(character => character).ToDictionary(group => group.Key, group => group.Count());
var expected = Histogram(sourceText);
var actual = Histogram(outputText);
var missing = expected.Sum(pair => Math.Max(0, pair.Value - actual.GetValueOrDefault(pair.Key)));
var extra = actual.Sum(pair => Math.Max(0, pair.Value - expected.GetValueOrDefault(pair.Key)));
var renderedPath = await ConversionService.ConvertAsync(result.Path, "pdf");
using var rendered = PdfDocument.Open(renderedPath);
var passed = validationErrors.Length == 0 && missing == 0 && extra == 0 && original.NumberOfPages == rendered.NumberOfPages;
var report = new
{
    passed, sourcePages = original.NumberOfPages, renderedPages = rendered.NumberOfPages,
    missingCharacters = missing, extraCharacters = extra, sourceCharacters = expected.Values.Sum(),
    outputCharacters = actual.Values.Sum(), conversionMilliseconds = timer.Elapsed.TotalMilliseconds,
    tables = docx.MainDocumentPart.Document.Descendants<W.Table>().Count(),
    textBoxes = docx.MainDocumentPart.Document.Descendants<W.TextBoxContent>().Count(),
    validationErrors, result.Warnings,
    note = "Character histograms do not prove reading order or visual fidelity. Inspect every rendered page; Word must be checked separately."
};
await File.WriteAllTextAsync(Path.Combine(directory, "report.json"), JsonSerializer.Serialize(report,
    new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(report));
return passed ? 0 : 1;
