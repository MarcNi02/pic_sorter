using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace pic_sorter.Models
{
    public class FolderDisplayItem : INotifyPropertyChanged
    {
        private int _number;

        public int Number
        {
            get => _number;
            set
            {
                if (_number != value)
                {
                    _number = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(DisplayNumber));
                }
            }
        }

        public string FolderName { get; set; } = string.Empty;
        public string FullPath { get; set; } = string.Empty;

        // Display number: 1-9, then 0 for the 10th folder
        public string DisplayNumber => Number < 9 ? (Number + 1).ToString() : "0";

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

