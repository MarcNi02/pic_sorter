using System.Text.Json.Serialization;

namespace pic_sorter.Models
{
    public class ProjectSettings
    {
        [JsonPropertyName("lastUsedProject")]
        public ProjectData? LastUsedProject { get; set; }
    }

    public class ProjectData
    {
        [JsonPropertyName("sourceFolderPath")]
        public string SourceFolderPath { get; set; } = string.Empty;

        [JsonPropertyName("destinationFolders")]
        public List<string> DestinationFolders { get; set; } = new List<string>();

        [JsonPropertyName("lastOpenedDate")]
        public DateTime LastOpenedDate { get; set; } = DateTime.Now;
    }
}
