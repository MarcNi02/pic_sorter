namespace pic_sorter.Models
{
    public class FileMoveHistory
    {
        public string SourcePath { get; set; } = string.Empty;
        public string DestinationPath { get; set; } = string.Empty;
        public int OriginalIndex { get; set; }
        public int FolderIndex { get; set; }

        public FileMoveHistory(string sourcePath, string destinationPath, int originalIndex, int folderIndex)
        {
            SourcePath = sourcePath;
            DestinationPath = destinationPath;
            OriginalIndex = originalIndex;
            FolderIndex = folderIndex;
        }
    }
}
