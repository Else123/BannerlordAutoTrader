namespace AutoTrader.Report
{
    /// <summary>How a displayed value is judged. Colour is never the only signal: the text keeps its sign or words.</summary>
    public enum ReportStatus
    {
        Neutral,
        Positive,
        Negative
    }

    /// <summary>
    /// The status colours of the UI rubric (docs/design/PRINZIPIEN.md, principle 6). The one place the
    /// hex values live; the prefab test uses them as its allowlist.
    /// </summary>
    public static class ReportColors
    {
        public const string Positive = "#61BF55";
        public const string Negative = "#F44242";
        public const string Neutral = "#F4E1C4";

        public static string For(ReportStatus status)
        {
            switch (status)
            {
                case ReportStatus.Positive:
                    return Positive;
                case ReportStatus.Negative:
                    return Negative;
                default:
                    return Neutral;
            }
        }
    }
}
