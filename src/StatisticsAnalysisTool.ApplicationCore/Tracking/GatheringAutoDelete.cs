namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum GatheringAutoDelete
{
    Unknown = 0,
    NeverDelete = 1,
    DeleteAfter7Days = 2,
    DeleteAfter14Days = 3,
    DeleteAfter30Days = 4,
    DeleteAfter365Days = 5
}
