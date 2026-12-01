using System.Globalization;
using LocalConverter.Core;

namespace LocalConverter.App;

public static class PdfUiText
{
    private static bool Spanish => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es";
    public static string T(string spanish, string english) => Spanish ? spanish : english;
    public static string Home => T("Inicio", "Home");
    public static string Convert => T("Convertir archivos", "Convert files");
    public static string PdfTools => T("Herramientas PDF", "PDF tools");
    public static string HomeSubtitle => T("Elige qué quieres hacer con tus archivos.", "Choose what you want to do with your files.");
    public static string ConvertDescription => T("Cambia el formato de imágenes, documentos, vídeo y audio.", "Change the format of images, documents, video and audio.");
    public static string PdfDescription => T("Une, separa y organiza páginas. Trabaja con tus PDFs sin conexión.", "Merge, split and organize pages. Work with PDFs offline.");
    public static string PickFiles => T("Añadir archivos", "Add files");
    public static string ChooseTool => T("Elige una herramienta", "Choose a tool");
    public static string InputFiles => T("Archivos de entrada", "Input files");
    public static string Pages => T("Páginas (ej. 1,3,5-8)", "Pages (e.g. 1,3,5-8)");
    public static string Ranges => T("Rangos separados por ; (ej. 1-3;4-6)", "Ranges separated by ; (e.g. 1-3;4-6)");
    public static string Password => T("Contraseña actual (si procede)", "Current password (if needed)");
    public static string NewPassword => T("Nueva contraseña", "New password");
    public static string ExtraText => T("Texto de marca de agua", "Watermark text");
    public static string Run => T("Crear resultado", "Create result");
    public static string Cancel => T("Cancelar", "Cancel");
    public static string MoveUp => T("Subir", "Move up");
    public static string MoveDown => T("Bajar", "Move down");
    public static string Remove => T("Quitar", "Remove");
    public static string NoFiles => T("Añade un PDF o imágenes para empezar.", "Add a PDF or images to start.");
    public static string Destination => T("Elige el archivo o carpeta de destino.", "Choose the destination file or folder.");
    public static string Success(int count) => T($"Se crearon {count} archivo(s).", $"Created {count} file(s).");
    public static string Existing => T("Ya existe el destino. ¿Quieres elegir otro nombre?", "The destination already exists. Choose a different name?");
    public static string SignedWarning => T("Este PDF puede contener firmas digitales. Modificarlo puede invalidarlas. ¿Continuar?", "This PDF may contain digital signatures. Editing it may invalidate them. Continue?");
    public static string LossyWarning => T("La reducción de imágenes puede disminuir su calidad. No se garantiza que el archivo quede más pequeño.", "Image reduction may lower quality. A smaller file is not guaranteed.");

    public static IReadOnlyList<PdfAction> CatalogActions =>
    [
        PdfAction.Merge, PdfAction.SplitPages, PdfAction.Extract, PdfAction.Delete, PdfAction.Reorder,
        PdfAction.Rotate, PdfAction.Crop, PdfAction.Number, PdfAction.Watermark,
        PdfAction.CompressLossless, PdfAction.PdfToJpg, PdfAction.ImagesToPdf,
        PdfAction.Protect, PdfAction.Unlock, PdfAction.Ocr
    ];

    public static string Category(string key) => key switch
    {
        "organize" => T("Organizar", "Organize"),
        "edit" => T("Editar", "Edit"),
        "optimize" => T("Optimizar", "Optimize"),
        "convert" => T("Convertir", "Convert"),
        "security" => T("Seguridad", "Security"),
        _ => T("Todas", "All")
    };

    public static string CategoryOf(PdfAction action) => action switch
    {
        PdfAction.Merge or PdfAction.SplitPages or PdfAction.Extract or PdfAction.Delete or PdfAction.Reorder => "organize",
        PdfAction.Rotate or PdfAction.Crop or PdfAction.Number or PdfAction.Watermark => "edit",
        PdfAction.CompressLossless or PdfAction.Ocr => "optimize",
        PdfAction.PdfToJpg or PdfAction.ImagesToPdf => "convert",
        _ => "security"
    };

    public static string Description(PdfAction action) => action switch
    {
        PdfAction.Merge => T("Combina varios PDF en el orden que elijas.", "Combine PDFs in the order you choose."),
        PdfAction.SplitPages => T("Crea un PDF por página o por intervalo.", "Create one PDF per page or range."),
        PdfAction.Extract => T("Guarda las páginas elegidas en un PDF.", "Save chosen pages in one PDF."),
        PdfAction.Delete => T("Quita las páginas que marques.", "Remove the pages you mark."),
        PdfAction.Reorder => T("Arrastra las páginas para cambiar su orden.", "Drag pages into the order you want."),
        PdfAction.Rotate => T("Gira todas las páginas o solo algunas.", "Rotate all pages or just a few."),
        PdfAction.Crop => T("Recorta los márgenes de las páginas.", "Crop page margins."),
        PdfAction.Number => T("Añade números a las páginas.", "Add numbers to pages."),
        PdfAction.Watermark => T("Añade una marca de agua de texto.", "Add a text watermark."),
        PdfAction.CompressLossless => T("Elige entre compresión sin pérdida y reducción de imágenes.", "Choose lossless compression or image reduction."),
        PdfAction.Ocr => T("Reconoce texto en páginas escaneadas y crea un PDF buscable sin alterar las páginas con texto.", "Recognize scanned pages and create a searchable PDF while preserving pages with text."),
        PdfAction.PdfToJpg => T("Exporta las páginas como JPG o PNG.", "Export pages as JPG or PNG."),
        PdfAction.ImagesToPdf => T("Une imágenes (JPG, PNG, WEBP, HEIC, AVIF…) en un PDF.", "Combine images (JPG, PNG, WEBP, HEIC, AVIF…) into a PDF."),
        PdfAction.Protect => T("Añade una contraseña al PDF.", "Add a password to the PDF."),
        PdfAction.Unlock => T("Elimina la contraseña de un PDF propio.", "Remove a password from your PDF."),
        _ => ""
    };

    public static string RunLabel(PdfAction action) => action switch
    {
        PdfAction.Merge => T("Unir PDF", "Merge PDF"),
        PdfAction.Ocr => T("Aplicar OCR", "Run OCR"),
        PdfAction.SplitPages or PdfAction.SplitRanges => T("Separar PDF", "Split PDF"),
        PdfAction.Extract => T("Extraer páginas", "Extract pages"),
        PdfAction.Delete => T("Eliminar páginas", "Remove pages"),
        PdfAction.Reorder => T("Guardar nuevo orden", "Save page order"),
        PdfAction.PdfToJpg or PdfAction.PdfToPng => T("Exportar imágenes", "Export images"),
        _ => Label(action)
    };

    public static string Label(PdfAction action) => action switch
    {
        PdfAction.Merge => T("Unir PDF", "Merge PDF"),
        PdfAction.Ocr => T("OCR: PDF buscable", "OCR: searchable PDF"),
        PdfAction.SplitPages => T("Separar PDF", "Split PDF"),
        PdfAction.SplitRanges => T("Separar por rangos", "Split by ranges"),
        PdfAction.Extract => T("Extraer páginas", "Extract pages"),
        PdfAction.Delete => T("Eliminar páginas", "Delete pages"),
        PdfAction.Reorder => T("Reordenar páginas", "Reorder pages"),
        PdfAction.Rotate => T("Rotar páginas", "Rotate pages"),
        PdfAction.Crop => T("Recortar páginas", "Crop pages"),
        PdfAction.Number => T("Numerar páginas", "Page numbers"),
        PdfAction.Watermark => T("Marca de agua", "Watermark"),
        PdfAction.Protect => T("Proteger PDF", "Protect PDF"),
        PdfAction.Unlock => T("Desproteger PDF", "Unlock PDF"),
        PdfAction.CompressLossless => T("Comprimir PDF", "Compress PDF"),
        PdfAction.CompressImages => T("Reducir imágenes", "Reduce images"),
        PdfAction.PdfToJpg => T("PDF a imagen", "PDF to image"),
        PdfAction.PdfToPng => T("PDF a PNG", "PDF to PNG"),
        PdfAction.ImagesToPdf => T("Imágenes a PDF", "Images to PDF"),
        _ => action.ToString()
    };
}
