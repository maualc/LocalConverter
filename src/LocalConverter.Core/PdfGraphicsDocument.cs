using PdfSharp.Pdf;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf.Advanced;

namespace LocalConverter.Core;

internal sealed class PdfGraphicsDocument : IDisposable
{
    private readonly string _workspace;
    internal string Path { get; }

    private PdfGraphicsDocument(string workspace)
    {
        _workspace = workspace;
        Path = System.IO.Path.Combine(workspace, "graphics.pdf");
    }

    internal static PdfGraphicsDocument Create(string source, CancellationToken cancellationToken)
    {
        var workspace = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "LocalConverter", "docx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        var result = new PdfGraphicsDocument(workspace);
        try
        {
            using var pdf = PdfReader.Open(source, PdfDocumentOpenMode.Modify);
            var visited = new HashSet<PdfDictionary>();
            foreach (var page in pdf.Pages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                page.Contents.ReplaceContent(HideText(ContentReader.ReadContent(page)));
                HideForms(page.Elements.GetDictionary("/Resources"), visited, cancellationToken);
            }
            pdf.Save(result.Path);
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    private static CSequence HideText(CSequence content)
    {
        var output = new CSequence();
        foreach (var item in content)
        {
            if (item is COperator operation && operation.OpCode.Name == "Tr") continue;
            output.Add(item);
            if (item is COperator begin && begin.OpCode.Name == "BT")
            {
                foreach (var invisible in ContentReader.ReadContent("3 Tr\n"u8.ToArray())) output.Add(invisible);
            }
        }
        return output;
    }

    private static void HideForms(PdfDictionary? resources, HashSet<PdfDictionary> visited,
        CancellationToken cancellationToken)
    {
        var objects = resources?.Elements.GetDictionary("/XObject");
        if (objects is null) return;
        foreach (var item in objects.Elements.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var form = (item is PdfReference reference ? reference.Value : item) as PdfDictionary;
            if (form?.Elements.GetName("/Subtype") != "/Form" || !visited.Add(form) || form.Stream is null) continue;
            var content = HideText(ContentReader.ReadContent(form.Stream.UnfilteredValue)).ToContent();
            form.Elements.Remove("/Filter");
            form.Elements.Remove("/DecodeParms");
            form.Stream.Value = content;
            HideForms(form.Elements.GetDictionary("/Resources"), visited, cancellationToken);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_workspace, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
