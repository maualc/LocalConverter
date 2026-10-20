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

    public static string Label(PdfAction action) => action switch
    {
        PdfAction.Merge => T("Unir PDF", "Merge PDF"),
        PdfAction.SplitPages => T("Separar por página", "Split by page"),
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
        PdfAction.CompressLossless => T("Comprimir sin pérdida", "Compress losslessly"),
        PdfAction.CompressImages => T("Reducir imágenes", "Reduce images"),
        PdfAction.PdfToJpg => T("PDF a JPG", "PDF to JPG"),
        PdfAction.PdfToPng => T("PDF a PNG", "PDF to PNG"),
        PdfAction.ImagesToPdf => T("Imágenes a PDF", "Images to PDF"),
        _ => action.ToString()
    };
}
