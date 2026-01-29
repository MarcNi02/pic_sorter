using System.IO;
using System.Text.Json;
using pic_sorter.Models;

namespace pic_sorter.Services
{
    public static class SettingsManager
    {
        private static readonly string AppDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PictureSorter");

        private static readonly string SettingsFilePath = Path.Combine(AppDataFolder, "settings.json");

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        /// <summary>
        /// Saves the project settings to disk
        /// </summary>
        public static bool SaveSettings(ProjectSettings settings)
        {
            try
            {
                // Ensure the directory exists
                if (!Directory.Exists(AppDataFolder))
                {
                    Directory.CreateDirectory(AppDataFolder);
                }

                // Serialize and save
                string json = JsonSerializer.Serialize(settings, JsonOptions);
                File.WriteAllText(SettingsFilePath, json);

                System.Diagnostics.Debug.WriteLine($"Settings saved to: {SettingsFilePath}");
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error saving settings: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Loads the project settings from disk
        /// </summary>
        public static ProjectSettings? LoadSettings()
        {
            try
            {
                if (!File.Exists(SettingsFilePath))
                {
                    System.Diagnostics.Debug.WriteLine("No settings file found.");
                    return null;
                }

                string json = File.ReadAllText(SettingsFilePath);
                var settings = JsonSerializer.Deserialize<ProjectSettings>(json, JsonOptions);

                System.Diagnostics.Debug.WriteLine($"Settings loaded from: {SettingsFilePath}");
                return settings;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading settings: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Checks if a settings file exists
        /// </summary>
        public static bool SettingsExist()
        {
            return File.Exists(SettingsFilePath);
        }

        /// <summary>
        /// Gets the full path to the settings file
        /// </summary>
        public static string GetSettingsFilePath()
        {
            return SettingsFilePath;
        }

        /// <summary>
        /// Deletes the settings file
        /// </summary>
        public static bool DeleteSettings()
        {
            try
            {
                if (File.Exists(SettingsFilePath))
                {
                    File.Delete(SettingsFilePath);
                    System.Diagnostics.Debug.WriteLine("Settings file deleted.");
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error deleting settings: {ex.Message}");
                return false;
            }
        }
    }
}
