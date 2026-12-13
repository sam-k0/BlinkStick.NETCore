using Newtonsoft.Json;
using System.Diagnostics;
public class Config
{
    public Tuple<int, int, int> ?StartupColor { get; set; }
    public bool ?TurnOffOnExit { get; set; }
    // "Light" | "Dark" | "System"; null means "System" (follow the OS).
    public string ?Theme { get; set; }
    // Animation mode: "Off" | "Sinewave" | "Droplet" | "Wave". null means "Off".
    public string ?AnimMode { get; set; }
}

public class ConfigWriter
{
    public Config loadedConfig;

    private string GetApplicationPath()
    {
        // Store config in the user's config directory (XDG), not next to the
        // executable. In Flatpak /app is read-only, and under `dotnet run`
        // MainModule points at the dotnet host.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var dir = string.IsNullOrWhiteSpace(configHome)
            ? Path.Combine(home, ".config")
            : configHome;
        dir = Path.Combine(dir, "BlinkStickLinux");
        Directory.CreateDirectory(dir);
        return dir;
    }


    public ConfigWriter()
    {
        // Check if config file exists
        if(!File.Exists(GetApplicationPath() + "/config.json"))
        {
            // Create a new config file with default values 
            var defaultConfig = new Config
            {
                StartupColor = new Tuple<int, int, int>(255, 0, 0),
                TurnOffOnExit = true
            };

            File.WriteAllText(GetApplicationPath()+"/config.json", JsonConvert.SerializeObject(defaultConfig));
        }
        // Load config file
        var config = JsonConvert.DeserializeObject<Config>(File.ReadAllText(GetApplicationPath()+"/config.json"));
        if (config == null)
        {
            throw new Exception("Failed to load config file");
        }
        loadedConfig = config;
    }

    public void Save(Config config)
    {
        File.WriteAllText(GetApplicationPath()+"/config.json", JsonConvert.SerializeObject(config));
    }

}