using System.Resources;

namespace LocalConverter.Core;

public static class AppText
{
    private static readonly ResourceManager Resources = new("LocalConverter.Core.Strings", typeof(AppText).Assembly);
    private static string Get(string name) => Resources.GetString(name) ?? name;

    public static string Subtitle => Get(nameof(Subtitle));
    public static string AddFiles => Get(nameof(AddFiles));
    public static string RemoveSelected => Get(nameof(RemoveSelected));
    public static string ClearList => Get(nameof(ClearList));
    public static string DragHint => Get(nameof(DragHint));
    public static string FileColumn => Get(nameof(FileColumn));
    public static string TypeColumn => Get(nameof(TypeColumn));
    public static string StatusColumn => Get(nameof(StatusColumn));
    public static string ProgressColumn => Get(nameof(ProgressColumn));
    public static string TargetColumn => Get(nameof(TargetColumn));
    public static string UseGeneralSetting => Get(nameof(UseGeneralSetting));
    public static string EmptyHint => Get(nameof(EmptyHint));
    public static string Images => Get(nameof(Images));
    public static string Media => Get(nameof(Media));
    public static string MediaHint => Get(nameof(MediaHint));
    public static string ConvertTo => Get(nameof(ConvertTo));
    public static string TransparencyHint => Get(nameof(TransparencyHint));
    public static string SameFormatHint => Get(nameof(SameFormatHint));
    public static string PdfTextHint => Get(nameof(PdfTextHint));
    public static string PdfDocxModeLabel => Get(nameof(PdfDocxModeLabel));
    public static string PdfDocxEditable => Get(nameof(PdfDocxEditable));
    public static string PdfDocxVisual => Get(nameof(PdfDocxVisual));
    public static string PdfDocxEditableHint => Get(nameof(PdfDocxEditableHint));
    public static string PdfDocxVisualHint => Get(nameof(PdfDocxVisualHint));
    public static string Documents => Get(nameof(Documents));
    public static string OutputHint => Get(nameof(OutputHint));
    public static string ConvertFiles => Get(nameof(ConvertFiles));
    public static string CompatibleFiles => Get(nameof(CompatibleFiles));
    public static string AllFiles => Get(nameof(AllFiles));
    public static string Image => Get(nameof(Image));
    public static string Pending => Get(nameof(Pending));
    public static string Converting => Get(nameof(Converting));
    public static string Cancel => Get(nameof(Cancel));
    public static string Cancelled => Get(nameof(Cancelled));
    public static string Cancelling => Get(nameof(Cancelling));
    public static string ImageTooLarge => Get(nameof(ImageTooLarge));
    public static string AdvancedImageOptions => Get(nameof(AdvancedImageOptions));
    public static string ImageQuality => Get(nameof(ImageQuality));
    public static string ImageLossless => Get(nameof(ImageLossless));
    public static string ImageKeepMetadata => Get(nameof(ImageKeepMetadata));
    public static string ImageKeepDepth => Get(nameof(ImageKeepDepth));
    public static string JpegBackground => Get(nameof(JpegBackground));
    public static string ImagePrecisionReduced => Get(nameof(ImagePrecisionReduced));
    public static string Warning => Get(nameof(Warning));
    public static string SkippedSameFormat => Get(nameof(SkippedSameFormat));
    public static string SkippedUnavailable => Get(nameof(SkippedUnavailable));
    public static string Done => Get(nameof(Done));
    public static string Error => Get(nameof(Error));
    public static string SelectionReadFailed => Get(nameof(SelectionReadFailed));
    public static string ConversionFailed => Get(nameof(ConversionFailed));
    public static string BatchErrors => Get(nameof(BatchErrors));
    public static string MoreErrors => Get(nameof(MoreErrors));
    public static string FileNotFound => Get(nameof(FileNotFound));
    public static string UnsupportedFormat => Get(nameof(UnsupportedFormat));
    public static string AlreadySameFormat => Get(nameof(AlreadySameFormat));
    public static string AnimatedImage => Get(nameof(AnimatedImage));
    public static string MultiFrameImage => Get(nameof(MultiFrameImage));
    public static string EngineMissing => Get(nameof(EngineMissing));
    public static string MediaEngineMissing => Get(nameof(MediaEngineMissing));
    public static string MediaNoAudio => Get(nameof(MediaNoAudio));
    public static string MediaFailed => Get(nameof(MediaFailed));
    public static string EngineStartFailed => Get(nameof(EngineStartFailed));
    public static string ConversionTimedOut => Get(nameof(ConversionTimedOut));
    public static string DocumentFailed => Get(nameof(DocumentFailed));
    public static string NoAvailableName => Get(nameof(NoAvailableName));
    public static string PdfHasNoText => Get(nameof(PdfHasNoText));
    public static string OcrEngineMissing => Get(nameof(OcrEngineMissing));
    public static string OcrFailed => Get(nameof(OcrFailed));

    public static string FileCount(int count) => string.Format(Get(count == 1 ? "FileCountOne" : "FileCountMany"), count);
    public static string Finished(int converted, int skipped, int errors) =>
        string.Format(Get("Finished"), converted, skipped, errors);
}
