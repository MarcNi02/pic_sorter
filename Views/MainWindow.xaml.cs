using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using pic_sorter.Services;
using pic_sorter.ViewModels;

namespace pic_sorter.Views
{
    public partial class MainWindow : Window
    {
        private readonly MainWindowViewModel _viewModel;
        private const int PreviewSize = 50;
        private string[] _currentFiles = Array.Empty<string>();

        public MainWindow()
        {
            InitializeComponent();

            // Maximize window to full screen
            WindowState = WindowState.Maximized;

            _viewModel = new MainWindowViewModel();
            DataContext = _viewModel;
            
            // Add keyboard event handler
            PreviewKeyDown += MainWindow_PreviewKeyDown;

            // Auto-load last project
            Loaded += MainWindow_Loaded;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadLastProjectAsync();
        }

        private async Task LoadLastProjectAsync()
        {
            try
            {
                var lastProject = _viewModel.LoadLastProject();
                if (lastProject != null)
                {
                    // Restore the project
                    _viewModel.RestoreProject(lastProject);

                    // If source folder is valid, load images automatically
                    if (!string.IsNullOrEmpty(lastProject.SourceFolderPath) && 
                        Directory.Exists(lastProject.SourceFolderPath))
                    {
                        string[] files = Directory.GetFiles(lastProject.SourceFolderPath, "*.*")
                            .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                                       f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                                       f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                            .ToArray();

                        if (files.Length > 0)
                        {
                            _currentFiles = files;
                            ImageDisplayArea.Items.Clear();
                            ImageCountText.Text = $"Images: {files.Length}";
                            await LoadImagesAsync(files);

                            System.Diagnostics.Debug.WriteLine($"Last project loaded: {files.Length} images from {lastProject.SourceFolderPath}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error auto-loading project: {ex.Message}");
            }
        }

        private async void SourceFolderButton_Click(object sender, RoutedEventArgs e)
        {
            var result = await _viewModel.SelectSourceFolderAsync();
            if (result == null)
                return;

            var (files, folderPath) = result.Value;
            _currentFiles = files;

            ImageDisplayArea.Items.Clear();
            ImageCountText.Text = $"Images: {files.Length}";
            await LoadImagesAsync(files);
        }

        private async Task LoadImagesAsync(string[] files)
        {
            var containerMap = new Dictionary<string, Border>();

            foreach (string file in files)
            {
                Border container = new Border
                {
                    Width = PreviewSize + 6,
                    Height = PreviewSize + 6,
                    Margin = new Thickness(3),
                    Background = new SolidColorBrush(Color.FromRgb(240, 240, 240)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(200, 200, 200)),
                    BorderThickness = new Thickness(1)
                };

                TextBlock loadingIndicator = new TextBlock
                {
                    Text = "...",
                    FontSize = 20,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 100, 100))
                };

                container.Child = loadingIndicator;
                ImageDisplayArea.Items.Add(container);
                containerMap[file] = container;
            }

            var loadTasks = files.Select(file => LoadSingleImageIntoContainerAsync(file, containerMap[file])).ToArray();
            await Task.WhenAll(loadTasks);

            System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] All {files.Length} images loaded!");
        }

        private async Task LoadSingleImageIntoContainerAsync(string filePath, Border container)
        {
            var bitmap = await _viewModel.LoadSingleImageAsync(filePath, PreviewSize);

            await Dispatcher.InvokeAsync(() =>
            {
                if (bitmap != null)
                {
                    Image img = new Image
                    {
                        Source = bitmap,
                        Width = PreviewSize,
                        Height = PreviewSize,
                        Stretch = Stretch.Uniform
                    };

                    container.Child = img;
                    container.Background = Brushes.Transparent;
                    container.BorderBrush = Brushes.Transparent;
                }
                else
                {
                    TextBlock errorIndicator = new TextBlock
                    {
                        Text = "✖",
                        FontSize = 16,
                        Foreground = Brushes.Red,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = "Failed to load image"
                    };
                    container.Child = errorIndicator;
                }
            });
        }

        private void SelectExistingFolder_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.SelectExistingFolders();
        }

        private void CreateNewFolder_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.CreateNewFolder();
        }

        private void RemoveFolderFromIcon_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem menuItem && menuItem.Tag is string folderPath)
            {
                _viewModel.RemoveFolder(folderPath);
            }
        }

        private async void StartSorting_Click(object sender, RoutedEventArgs e)
        {
            if (_currentFiles.Length == 0)
            {
                MessageBox.Show("Please select a source folder with images first.", "No Images",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!_viewModel.CanStartSorting)
            {
                MessageBox.Show("Please add at least one destination folder before sorting.", "No Folders",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            await _viewModel.StartSortingModeAsync(_currentFiles);
        }

        private void ExitSorting_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show("Are you sure you want to exit sorting mode?\nUnsorted images will remain in the source folder.",
                "Exit Sorting", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                _viewModel.IsSortingMode = false;
            }
        }

        private async void MainWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (!_viewModel.IsSortingMode)
                return;

            switch (e.Key)
            {
                case System.Windows.Input.Key.Right:
                    await _viewModel.MoveToNextImageAsync();
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.Left:
                    await _viewModel.MoveToPreviousImageAsync();
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.Back:
                    await _viewModel.UndoLastMoveAsync();
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.Z:
                    if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
                    {
                        await _viewModel.UndoLastMoveAsync();
                        e.Handled = true;
                    }
                    break;

                case System.Windows.Input.Key.Escape:
                    ExitSorting_Click(sender, new RoutedEventArgs());
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.D1:
                case System.Windows.Input.Key.NumPad1:
                    await _viewModel.MoveCurrentImageToFolderAsync(0);
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.D2:
                case System.Windows.Input.Key.NumPad2:
                    await _viewModel.MoveCurrentImageToFolderAsync(1);
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.D3:
                case System.Windows.Input.Key.NumPad3:
                    await _viewModel.MoveCurrentImageToFolderAsync(2);
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.D4:
                case System.Windows.Input.Key.NumPad4:
                    await _viewModel.MoveCurrentImageToFolderAsync(3);
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.D5:
                case System.Windows.Input.Key.NumPad5:
                    await _viewModel.MoveCurrentImageToFolderAsync(4);
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.D6:
                case System.Windows.Input.Key.NumPad6:
                    await _viewModel.MoveCurrentImageToFolderAsync(5);
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.D7:
                case System.Windows.Input.Key.NumPad7:
                    await _viewModel.MoveCurrentImageToFolderAsync(6);
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.D8:
                case System.Windows.Input.Key.NumPad8:
                    await _viewModel.MoveCurrentImageToFolderAsync(7);
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.D9:
                case System.Windows.Input.Key.NumPad9:
                    await _viewModel.MoveCurrentImageToFolderAsync(8);
                    e.Handled = true;
                    break;

                case System.Windows.Input.Key.D0:
                case System.Windows.Input.Key.NumPad0:
                    await _viewModel.MoveCurrentImageToFolderAsync(9);
                    e.Handled = true;
                    break;
            }
        }

        private void ClearSettings_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show("Are you sure you want to clear all saved settings?\nThis will remove the saved project configuration.",
                "Clear Settings", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                if (SettingsManager.DeleteSettings())
                {
                    MessageBox.Show("Settings cleared successfully.", "Success",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
        }

        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void About_Click(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("Picture Sorter v1.0\n\n" +
                           "A simple tool to quickly sort images into folders.\n\n" +
                           $"Settings stored at:\n{SettingsManager.GetSettingsFilePath()}",
                           "About Picture Sorter",
                           MessageBoxButton.OK,
                           MessageBoxImage.Information);
        }

        private async void TodayImage_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is Border border && border.Tag is int imageIndex)
            {
                await _viewModel.NavigateToImageAsync(imageIndex);
            }
        }
    }
}