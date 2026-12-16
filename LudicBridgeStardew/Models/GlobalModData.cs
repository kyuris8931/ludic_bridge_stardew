namespace LudicBridgeStardew.Models
{
    /// <summary>
    /// Global mod data stored outside individual save files so it can be accessed on the Title Screen.
    /// </summary>
    public class GlobalModData
    {
        public int PlayTickets { get; set; } = 0;
        public string TargetIP { get; set; } = string.Empty;
        public int TargetPort { get; set; } = 8080;
    }
}
