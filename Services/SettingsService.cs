using System.Text.Json;
using GoVeeSmartDashboard.Models;

namespace GoVeeSmartDashboard.Services;

public sealed class SettingsService
{
    private readonly string _file = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GoveeSmartDashboard", "settings.json");

    public async Task<AppSettings> LoadAsync()
    {
        try
        {
            if (!File.Exists(_file)) return new AppSettings();
            await using var stream = File.OpenRead(_file);
            return await JsonSerializer.DeserializeAsync<AppSettings>(stream) ?? new AppSettings();
        }
        catch { return new AppSettings(); }
    }

    private readonly SemaphoreSlim _saveLock = new(1, 1);

    public async Task SaveAsync(AppSettings settings)
    {
        await _saveLock.WaitAsync();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            await using var stream = File.Create(_file);
            await JsonSerializer.SerializeAsync(stream, settings, new JsonSerializerOptions { WriteIndented = true });
        }
        finally { _saveLock.Release(); }
    }
}
