using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using pic_sorter.Models;
using pic_sorter.Services;

namespace pic_sorter.ViewModels
{
    public class MainWindowViewModel : INotifyPropertyChanged
    {
        private const int MaxFolders = 10;
        private const int MaxConcurrentImageLoads = 8;
        private readonly SemaphoreSlim imageLockSemaphore = new SemaphoreSlim(MaxConcurrentImageLoads);

        private bool _isDestinationPanelVisible;
        private bool _isSortingMode;
        private int _currentImageIndex;
        private string[] _imageFiles = Array.Empty<string>();
        private BitmapImage? _currentImage;
        private readonly Dictionary<int, BitmapImage?> _imageCache = new Dictionary<int, BitmapImage?>();
        private readonly SemaphoreSlim _cacheLock = new SemaphoreSlim(1);
        private const int CacheRadius = 16; // Pre-load 16 images before and after
        private readonly Stack<FileMoveHistory> _undoHistory = new Stack<FileMoveHistory>();
        private string _currentSourceFolder = string.Empty;
        private bool _showTodayPreview;
        private ObservableCollection<TodayImageItem> _todayImages = new ObservableCollection<TodayImageItem>();

        public MainWindowViewModel()
        {
            DestinationFolders = new ObservableCollection<FolderDisplayItem>();
            TodayImages = new ObservableCollection<TodayImageItem>();
        }

        public string CurrentSourceFolder
        {
            get => _currentSourceFolder;
            set
            {
                _currentSourceFolder = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<FolderDisplayItem> DestinationFolders { get; }

        public bool IsDestinationPanelVisible
        {
            get => _isDestinationPanelVisible;
            set
            {
                _isDestinationPanelVisible = value;
                OnPropertyChanged();
            }
        }

        public bool IsSortingMode
        {
            get => _isSortingMode;
            set
            {
                _isSortingMode = value;
                OnPropertyChanged();
            }
        }

        public int CurrentImageIndex
        {
            get => _currentImageIndex;
            set
            {
                _currentImageIndex = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CurrentImageNumber));
                OnPropertyChanged(nameof(TotalImages));
            }
        }

        public BitmapImage? CurrentImage
        {
            get => _currentImage;
            set
            {
                _currentImage = value;
                OnPropertyChanged();
            }
        }

        public int CurrentImageNumber => _currentImageIndex + 1;
        public int TotalImages => _imageFiles.Length;
        public bool CanUndo => _undoHistory.Count > 0;

        public bool ShowTodayPreview
        {
            get => _showTodayPreview;
            set
            {
                _showTodayPreview = value;
                OnPropertyChanged();
                if (value)
                {
                    LoadTodayImagesAsync();
                }
            }
        }

        public ObservableCollection<TodayImageItem> TodayImages
        {
            get => _todayImages;
            set
            {
                _todayImages = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public async Task<(string[] files, string folderPath)?> SelectSourceFolderAsync()
        {
            OpenFolderDialog dialog = new OpenFolderDialog
            {
                Multiselect = false,
                Title = "Select a folder with pictures"
            };

            if (dialog.ShowDialog() == true)
            {
                string folderPath = dialog.FolderName;
                string[] files = Directory.GetFiles(folderPath, "*.*")
                    .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                               f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                               f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                    .ToArray();

                if (files.Length > 0)
                {
                    CurrentSourceFolder = folderPath;
                    IsDestinationPanelVisible = true;
                    SaveCurrentProject(); // Auto-save when source folder is selected
                    return (files, folderPath);
                }
            }

            return null;
        }

        public async Task<BitmapImage?> LoadSingleImageAsync(string filePath, int previewSize)
        {
            await imageLockSemaphore.WaitAsync();
            try
            {
                var startTime = DateTime.Now;
                System.Diagnostics.Debug.WriteLine($"[{startTime:HH:mm:ss.fff}] Start loading: {Path.GetFileName(filePath)}");

                byte[] imageBytes = await Task.Run(() => File.ReadAllBytes(filePath));

                BitmapImage bitmap = await Task.Run(() =>
                {
                    using (var stream = new MemoryStream(imageBytes))
                    {
                        BitmapImage bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.StreamSource = stream;
                        bmp.DecodePixelWidth = previewSize;
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();
                        return bmp;
                    }
                });

                var elapsed = DateTime.Now - startTime;
                System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Done loading: {Path.GetFileName(filePath)} (took {elapsed.TotalMilliseconds:F0}ms)");

                return bitmap;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Failed: {Path.GetFileName(filePath)} - {ex.Message}");
                return null;
            }
            finally
            {
                imageLockSemaphore.Release();
            }
        }

        public bool CanAddFolder()
        {
            return DestinationFolders.Count < MaxFolders;
        }

        public bool CanStartSorting => DestinationFolders.Count > 0;

        public async Task StartSortingModeAsync(string[] files)
        {
            _imageFiles = files;
            _currentImageIndex = 0;
            _imageCache.Clear();
            _undoHistory.Clear();
            IsSortingMode = true;

            await LoadCurrentImageAsync();
        }

        private async Task LoadCurrentImageAsync()
        {
            if (_currentImageIndex < 0 || _currentImageIndex >= _imageFiles.Length)
                return;

            // Load current image
            var image = await GetCachedImageAsync(_currentImageIndex, 1000);
            CurrentImage = image;

            // Update today's images if preview is visible
            if (ShowTodayPreview)
            {
                await LoadTodayImagesAsync();
            }

            // Pre-load adjacent images in background
            _ = Task.Run(async () =>
            {
                for (int offset = 1; offset <= CacheRadius; offset++)
                {
                    int nextIndex = _currentImageIndex + offset;
                    int prevIndex = _currentImageIndex - offset;

                    if (nextIndex < _imageFiles.Length)
                        await GetCachedImageAsync(nextIndex, 1000);

                    if (prevIndex >= 0)
                        await GetCachedImageAsync(prevIndex, 1000);
                }
            });
        }

        private async Task LoadTodayImagesAsync()
        {
            if (_currentImageIndex < 0 || _currentImageIndex >= _imageFiles.Length)
                return;

            try
            {
                var currentFilePath = _imageFiles[_currentImageIndex];
                var currentFileDate = GetPhotoDate(currentFilePath).Date;

                // Check if we need to reload (date changed) or just update current marker
                if (TodayImages.Count > 0)
                {
                    var firstImageDate = GetPhotoDate(TodayImages[0].FilePath).Date;
                    if (firstImageDate == currentFileDate)
                    {
                        // Just update the IsCurrent flags
                        foreach (var item in TodayImages)
                        {
                            item.IsCurrent = item.Index == _currentImageIndex;
                        }
                        return;
                    }
                }

                // Find all images from the same day
                var todayFiles = _imageFiles
                    .Select((file, index) => new { File = file, Index = index })
                    .Where(x => GetPhotoDate(x.File).Date == currentFileDate)
                    .ToList();

                // Clear and reload
                TodayImages.Clear();

                foreach (var item in todayFiles)
                {
                    var thumbnail = await LoadSingleImageAsync(item.File, 50);
                    var fileName = Path.GetFileName(item.File);
                    var isCurrent = item.Index == _currentImageIndex;

                    TodayImages.Add(new TodayImageItem
                    {
                        Thumbnail = thumbnail,
                        FileName = fileName,
                        FilePath = item.File,
                        Index = item.Index,
                        IsCurrent = isCurrent
                    });
                }

                System.Diagnostics.Debug.WriteLine($"Loaded {TodayImages.Count} images from {currentFileDate:yyyy-MM-dd}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading today's images: {ex.Message}");
            }
        }

        private async Task<BitmapImage?> GetCachedImageAsync(int index, int maxSize)
        {
            if (index < 0 || index >= _imageFiles.Length)
                return null;

            await _cacheLock.WaitAsync();
            try
            {
                if (_imageCache.TryGetValue(index, out var cachedImage))
                {
                    System.Diagnostics.Debug.WriteLine($"Cache hit for index {index}");
                    return cachedImage;
                }
            }
            finally
            {
                _cacheLock.Release();
            }

            // Load image
            var image = await LoadSingleImageAsync(_imageFiles[index], maxSize);

            await _cacheLock.WaitAsync();
            try
            {
                // Keep cache size reasonable (remove items far from current index)
                var keysToRemove = _imageCache.Keys
                    .Where(k => Math.Abs(k - _currentImageIndex) > CacheRadius * 2)
                    .ToList();

                foreach (var key in keysToRemove)
                {
                    _imageCache.Remove(key);
                }

                _imageCache[index] = image;
            }
            finally
            {
                _cacheLock.Release();
            }

            return image;
        }

        public async Task<bool> MoveToNextImageAsync()
        {
            if (_currentImageIndex < _imageFiles.Length - 1)
            {
                CurrentImageIndex++;
                await LoadCurrentImageAsync();
                return true;
            }
            return false;
        }

        public async Task<bool> MoveToPreviousImageAsync()
        {
            if (_currentImageIndex > 0)
            {
                CurrentImageIndex--;
                await LoadCurrentImageAsync();
                return true;
            }
            return false;
        }

        public async Task NavigateToImageAsync(int imageIndex)
        {
            if (imageIndex >= 0 && imageIndex < _imageFiles.Length)
            {
                CurrentImageIndex = imageIndex;
                await LoadCurrentImageAsync();
            }
        }

        public async Task<bool> MoveCurrentImageToFolderAsync(int folderIndex)
        {
            if (folderIndex < 0 || folderIndex >= DestinationFolders.Count)
                return false;

            if (_currentImageIndex < 0 || _currentImageIndex >= _imageFiles.Length)
                return false;

            try
            {
                string sourceFile = _imageFiles[_currentImageIndex];
                string destinationFolder = DestinationFolders[folderIndex].FullPath;
                string fileName = Path.GetFileName(sourceFile);
                string destinationFile = Path.Combine(destinationFolder, fileName);

                // Handle duplicate file names
                int counter = 1;
                string fileNameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
                string extension = Path.GetExtension(fileName);

                while (File.Exists(destinationFile))
                {
                    destinationFile = Path.Combine(destinationFolder, $"{fileNameWithoutExt}_{counter}{extension}");
                    counter++;
                }

                File.Move(sourceFile, destinationFile);
                System.Diagnostics.Debug.WriteLine($"Moved {fileName} to {DestinationFolders[folderIndex].FolderName}");

                // Record the move for undo functionality
                _undoHistory.Push(new FileMoveHistory(sourceFile, destinationFile, _currentImageIndex, folderIndex));
                OnPropertyChanged(nameof(CanUndo));

                // Remove from array and cache
                await _cacheLock.WaitAsync();
                try
                {
                    _imageCache.Remove(_currentImageIndex);
                    var newFiles = _imageFiles.Where((f, i) => i != _currentImageIndex).ToArray();
                    _imageFiles = newFiles;

                    // Rebuild cache with new indices
                    var oldCache = new Dictionary<int, BitmapImage?>(_imageCache);
                    _imageCache.Clear();
                    foreach (var kvp in oldCache)
                    {
                        if (kvp.Key < _currentImageIndex)
                        {
                            _imageCache[kvp.Key] = kvp.Value;
                        }
                        else if (kvp.Key > _currentImageIndex)
                        {
                            _imageCache[kvp.Key - 1] = kvp.Value;
                        }
                    }
                }
                finally
                {
                    _cacheLock.Release();
                }

                // Load next image (stay at same index since array shifted)
                if (_currentImageIndex >= _imageFiles.Length)
                {
                    _currentImageIndex = _imageFiles.Length - 1;
                }

                if (_imageFiles.Length > 0)
                {
                    CurrentImageIndex = _currentImageIndex; // Trigger property changed
                    await LoadCurrentImageAsync();
                }
                else
                {
                    // All images sorted!
                    CurrentImage = null;
                    IsSortingMode = false;
                    MessageBox.Show("All images have been sorted!", "Sorting Complete",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }

                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error moving file: {ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        public List<string>? SelectExistingFolders()
        {
            if (!CanAddFolder())
            {
                MessageBox.Show($"Maximum of {MaxFolders} folders reached. Please remove a folder before adding new ones.",
                    "Maximum Folders", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            OpenFolderDialog dialog = new OpenFolderDialog
            {
                Multiselect = true, // Enable multi-select
                Title = "Select destination folders (you can select multiple)"
            };

            if (dialog.ShowDialog() == true)
            {
                var selectedFolders = dialog.FolderNames;
                var addedFolders = new List<string>();

                // Filter out duplicates and folders that would exceed max limit
                var foldersToAdd = new List<string>();
                foreach (var folderPath in selectedFolders)
                {
                    if (DestinationFolders.Any(f => f.FullPath == folderPath))
                    {
                        // Skip duplicates silently
                        continue;
                    }

                    if (DestinationFolders.Count + foldersToAdd.Count >= MaxFolders)
                    {
                        MessageBox.Show($"Cannot add all selected folders. Maximum of {MaxFolders} folders reached.",
                            "Maximum Folders", MessageBoxButton.OK, MessageBoxImage.Warning);
                        break;
                    }

                    foldersToAdd.Add(folderPath);
                }

                // Sort alphabetically before adding
                foldersToAdd.Sort(StringComparer.OrdinalIgnoreCase);

                // Add folders to the end of the list
                foreach (var folderPath in foldersToAdd)
                {
                    AddFolder(folderPath);
                    addedFolders.Add(folderPath);
                }

                if (addedFolders.Count > 0)
                {
                    MessageBox.Show($"Added {addedFolders.Count} folder(s) successfully.",
                        "Folders Added", MessageBoxButton.OK, MessageBoxImage.Information);
                }

                return addedFolders;
            }

            return null;
        }

        public string? CreateNewFolder()
        {
            if (!CanAddFolder())
            {
                MessageBox.Show($"Maximum of {MaxFolders} folders reached. Please remove a folder before adding a new one.",
                    "Maximum Folders", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            OpenFolderDialog dialog = new OpenFolderDialog
            {
                Multiselect = false,
                Title = "Select location where you want to create a new folder"
            };

            if (dialog.ShowDialog() == true)
            {
                string parentPath = dialog.FolderName;
                string? folderName = PromptForInput("Enter new folder name:", "Create New Folder");

                if (!string.IsNullOrWhiteSpace(folderName))
                {
                    try
                    {
                        string newFolderPath = Path.Combine(parentPath, folderName);

                        if (!Directory.Exists(newFolderPath))
                        {
                            Directory.CreateDirectory(newFolderPath);

                            if (!DestinationFolders.Any(f => f.FullPath == newFolderPath))
                            {
                                AddFolder(newFolderPath);
                                MessageBox.Show($"Folder created successfully at:\n{newFolderPath}", "Success",
                                    MessageBoxButton.OK, MessageBoxImage.Information);
                                return newFolderPath;
                            }
                        }
                        else
                        {
                            var result = MessageBox.Show($"Folder already exists at:\n{newFolderPath}\n\nDo you want to add it as a destination?",
                                "Folder Exists", MessageBoxButton.YesNo, MessageBoxImage.Question);

                            if (result == MessageBoxResult.Yes && !DestinationFolders.Any(f => f.FullPath == newFolderPath))
                            {
                                AddFolder(newFolderPath);
                                return newFolderPath;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Error creating folder: {ex.Message}", "Error",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }

            return null;
        }

        public void RemoveFolder(string folderPath)
        {
            var folder = DestinationFolders.FirstOrDefault(f => f.FullPath == folderPath);
            if (folder != null)
            {
                DestinationFolders.Remove(folder);
                UpdateFolderNumbers();
                OnPropertyChanged(nameof(CanStartSorting));
                SaveCurrentProject(); // Auto-save when folder is removed
            }
        }

        public void MoveFolder(int fromIndex, int toIndex)
        {
            if (fromIndex < 0 || fromIndex >= DestinationFolders.Count ||
                toIndex < 0 || toIndex >= DestinationFolders.Count ||
                fromIndex == toIndex)
                return;

            var item = DestinationFolders[fromIndex];
            DestinationFolders.RemoveAt(fromIndex);
            DestinationFolders.Insert(toIndex, item);
            UpdateFolderNumbers();
        }

        private void AddFolder(string fullPath)
        {
            string folderName = Path.GetFileName(fullPath);
            if (string.IsNullOrEmpty(folderName))
                folderName = fullPath;

            DestinationFolders.Add(new FolderDisplayItem
            {
                Number = DestinationFolders.Count,
                FolderName = folderName,
                FullPath = fullPath
            });

            UpdateFolderNumbers();
            OnPropertyChanged(nameof(CanStartSorting));
            SaveCurrentProject(); // Auto-save when folder is added
        }

        private void UpdateFolderNumbers()
        {
            for (int i = 0; i < DestinationFolders.Count; i++)
            {
                DestinationFolders[i].Number = i;
            }
            
            // Trigger property changed for all items to update DisplayNumber
            OnPropertyChanged(nameof(DestinationFolders));
        }

        private string PromptForInput(string message, string title)
        {
            Window promptWindow = new Window
            {
                Title = title,
                Width = 400,
                Height = 150,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize
            };

            StackPanel panel = new StackPanel { Margin = new Thickness(10) };
            TextBlock textBlock = new TextBlock { Text = message, Margin = new Thickness(0, 0, 0, 10) };
            TextBox textBox = new TextBox { Margin = new Thickness(0, 0, 0, 10) };

            StackPanel buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            Button okButton = new Button
            {
                Content = "OK",
                Width = 75,
                Margin = new Thickness(0, 0, 10, 0),
                IsDefault = true
            };

            Button cancelButton = new Button
            {
                Content = "Cancel",
                Width = 75,
                IsCancel = true
            };

            okButton.Click += (s, e) => { promptWindow.DialogResult = true; };
            cancelButton.Click += (s, e) => { promptWindow.DialogResult = false; };

            buttonPanel.Children.Add(okButton);
            buttonPanel.Children.Add(cancelButton);

            panel.Children.Add(textBlock);
            panel.Children.Add(textBox);
            panel.Children.Add(buttonPanel);

            promptWindow.Content = panel;
            textBox.Focus();

            return promptWindow.ShowDialog() == true ? textBox.Text : string.Empty;
        }

        public async Task<bool> UndoLastMoveAsync()
        {
            if (_undoHistory.Count == 0)
                return false;

            try
            {
                var lastMove = _undoHistory.Pop();
                OnPropertyChanged(nameof(CanUndo));

                // Move the file back
                if (File.Exists(lastMove.DestinationPath))
                {
                    File.Move(lastMove.DestinationPath, lastMove.SourcePath);
                    System.Diagnostics.Debug.WriteLine($"Undone: Moved {Path.GetFileName(lastMove.SourcePath)} back from {DestinationFolders[lastMove.FolderIndex].FolderName}");

                    // Re-insert the file into the array at its original position
                    var filesList = _imageFiles.ToList();
                    filesList.Insert(lastMove.OriginalIndex, lastMove.SourcePath);
                    _imageFiles = filesList.ToArray();

                    // Adjust cache indices
                    await _cacheLock.WaitAsync();
                    try
                    {
                        var oldCache = new Dictionary<int, BitmapImage?>(_imageCache);
                        _imageCache.Clear();

                        foreach (var kvp in oldCache)
                        {
                            if (kvp.Key < lastMove.OriginalIndex)
                            {
                                _imageCache[kvp.Key] = kvp.Value;
                            }
                            else
                            {
                                _imageCache[kvp.Key + 1] = kvp.Value;
                            }
                        }
                    }
                    finally
                    {
                        _cacheLock.Release();
                    }

                    // Navigate to the restored image
                    CurrentImageIndex = lastMove.OriginalIndex;
                    await LoadCurrentImageAsync();

                    return true;
                }
                else
                {
                    MessageBox.Show($"Cannot undo: File not found at destination.\n{lastMove.DestinationPath}",
                        "Undo Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error undoing move: {ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        /// <summary>
        /// Gets the photo date from EXIF data, falls back to file dates if not available
        /// </summary>
        private DateTime GetPhotoDate(string filePath)
        {
            try
            {
                using (var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var decoder = BitmapDecoder.Create(fileStream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.Default);
                    if (decoder.Frames.Count > 0)
                    {
                        var metadata = decoder.Frames[0].Metadata as BitmapMetadata;
                        if (metadata != null)
                        {
                            // Try to get DateTaken from EXIF
                            var dateTaken = metadata.DateTaken;
                            if (!string.IsNullOrEmpty(dateTaken))
                            {
                                if (DateTime.TryParse(dateTaken, out DateTime result))
                                {
                                    return result;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error reading EXIF data from {Path.GetFileName(filePath)}: {ex.Message}");
            }

            // Fallback to file LastWriteTime (when file was last modified, often more accurate than CreationTime)
            return File.GetLastWriteTime(filePath);
        }

        /// <summary>
        /// Saves the current project configuration to settings
        /// </summary>
        public void SaveCurrentProject()
        {
            if (string.IsNullOrEmpty(CurrentSourceFolder) && DestinationFolders.Count == 0)
            {
                return; // Nothing to save
            }

            var settings = new ProjectSettings
            {
                LastUsedProject = new ProjectData
                {
                    SourceFolderPath = CurrentSourceFolder,
                    DestinationFolders = DestinationFolders.Select(f => f.FullPath).ToList(),
                    LastOpenedDate = DateTime.Now
                }
            };

            if (SettingsManager.SaveSettings(settings))
            {
                System.Diagnostics.Debug.WriteLine("Project settings saved successfully.");
            }
        }

        /// <summary>
        /// Loads the last used project configuration from settings
        /// </summary>
        public ProjectData? LoadLastProject()
        {
            var settings = SettingsManager.LoadSettings();
            return settings?.LastUsedProject;
        }

        /// <summary>
        /// Restores the project from saved settings
        /// </summary>
        public bool RestoreProject(ProjectData projectData)
        {
            try
            {
                // Validate that the source folder still exists
                if (!string.IsNullOrEmpty(projectData.SourceFolderPath) && 
                    Directory.Exists(projectData.SourceFolderPath))
                {
                    CurrentSourceFolder = projectData.SourceFolderPath;
                }

                // Restore destination folders
                DestinationFolders.Clear();
                foreach (var folderPath in projectData.DestinationFolders)
                {
                    if (Directory.Exists(folderPath))
                    {
                        string folderName = Path.GetFileName(folderPath);
                        if (string.IsNullOrEmpty(folderName))
                            folderName = folderPath;

                        DestinationFolders.Add(new FolderDisplayItem
                        {
                            Number = DestinationFolders.Count,
                            FolderName = folderName,
                            FullPath = folderPath
                        });
                    }
                }

                UpdateFolderNumbers();

                if (DestinationFolders.Count > 0)
                {
                    IsDestinationPanelVisible = true;
                    OnPropertyChanged(nameof(CanStartSorting));
                }

                System.Diagnostics.Debug.WriteLine($"Project restored: {DestinationFolders.Count} folders loaded.");
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error restoring project: {ex.Message}");
                return false;
            }
        }
    }
}
