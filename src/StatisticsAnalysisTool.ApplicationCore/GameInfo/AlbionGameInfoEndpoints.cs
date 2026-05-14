using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.GameInfo;

public static class AlbionGameInfoEndpoints
{
    public static Uri Resolve(AlbionServerLocation server)
    {
        return server switch
        {
            AlbionServerLocation.America =>
                new Uri("https://gameinfo.albiononline.com/"),
            AlbionServerLocation.Asia =>
                new Uri("https://gameinfo-sgp.albiononline.com/"),
            AlbionServerLocation.Europe =>
                new Uri("https://gameinfo-ams.albiononline.com/"),
            _ => throw new InvalidDataException(
                "The Albion server is not known yet.")
        };
    }
}
