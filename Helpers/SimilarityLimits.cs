using PUPaperTracker.Models;

namespace PUPaperTracker.Helpers;

// Central, fixed similarity limits. They are not editable from the Admin interface.
public static class SimilarityLimits
{
    public const double TitleThreshold = 45;
    public const double AbstractThreshold = 45;
    public const double PdfThreshold = 30;

    public static AppSetting CreateSettings() => new()
    {
        TitleThreshold = TitleThreshold,
        AbstractThreshold = AbstractThreshold,
        PdfThreshold = PdfThreshold
    };
}
