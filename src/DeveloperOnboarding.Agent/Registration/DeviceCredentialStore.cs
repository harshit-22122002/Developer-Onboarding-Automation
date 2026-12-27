using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace DeveloperOnboarding.Agent.Registration;

public record DeviceCredential(string ServerUrl, int DeviceId, string DeviceKey);

/// <summary>Keeps the device key encrypted with Windows DPAPI for the current user only.</summary>
public class DeviceCredentialStore
{
    private readonly string _path;

    public DeviceCredentialStore(IOptions<AgentOptions> options)
    {
        _path = Path.Combine(options.Value.ResolvedDataDirectory, "device.bin");
    }

    public DeviceCredential? Load()
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        try
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(_path), null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<DeviceCredential>(bytes);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return null;
        }
    }

    public void Save(DeviceCredential credential)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(credential);
        File.WriteAllBytes(_path, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
    }

    public void Delete() => File.Delete(_path);
}
