using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrintGo.Agent.Services;

/// <summary>
/// Saved pairing + preferences in %LocalAppData%\PrintGo\config.json.
/// The agent token is encrypted with Windows DPAPI for the current user.
/// </summary>
internal sealed class AgentConfig
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PrintGo.Agent.v1");
    private static string FilePath => Path.Combine(AppInfo.DataDir, "config.json");

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string ApiUrl { get; set; } = "";
    public string? WsUrl { get; set; }
    public string? AgentId { get; set; }
    public string? ShopId { get; set; }
    public string? ShopName { get; set; }
    public string? ProtectedToken { get; set; }
    public string DeviceName { get; set; } = Environment.MachineName;
    public bool Paused { get; set; }

    [JsonIgnore]
    public bool IsPaired => !string.IsNullOrEmpty(ProtectedToken) && !string.IsNullOrEmpty(AgentId);

    [JsonIgnore]
    public string? Token
    {
        get
        {
            if (string.IsNullOrEmpty(ProtectedToken)) return null;
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(ProtectedToken), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch (Exception ex)
            {
                Log.Error("Could not decrypt the saved token", ex);
                return null;
            }
        }
        set
        {
            ProtectedToken = value is null
                ? null
                : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser));
        }
    }

    public static AgentConfig Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var cfg = JsonSerializer.Deserialize<AgentConfig>(File.ReadAllText(FilePath), JsonOptions);
                if (cfg is not null)
                {
                    if (string.IsNullOrWhiteSpace(cfg.ApiUrl)) cfg.ApiUrl = AppInfo.Defaults.ApiUrl;
                    return cfg;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Could not read config.json, starting fresh", ex);
        }
        return new AgentConfig { ApiUrl = AppInfo.Defaults.ApiUrl };
    }

    public void Save()
    {
        Directory.CreateDirectory(AppInfo.DataDir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public void ClearPairing()
    {
        AgentId = null;
        ShopId = null;
        ShopName = null;
        ProtectedToken = null;
        WsUrl = null;
        Save();
    }
}
