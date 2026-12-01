using System.Text.Json;
using Pos.Application.Auth;

namespace Pos.Infrastructure.Security;

/// <summary>
/// Adaptador de <see cref="ILoginAttemptStore"/> sobre un archivo JSON local (ignorado por Git):
/// los bloqueos sobreviven a reinicios de la API. Escritura atómica (archivo temporal + reemplazo)
/// y acceso serializado dentro del proceso. No guarda contraseñas, solo contadores por usuario.
/// </summary>
public sealed class FileLoginAttemptStore(string path) : ILoginAttemptStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly object _gate = new();

    public string Path { get; } = System.IO.Path.GetFullPath(path);

    public LoginAttemptState Get(string key)
    {
        lock (_gate)
            return Load().TryGetValue(key, out var state) ? state : LoginAttemptState.None;
    }

    public LoginAttemptState RecordFailure(string key)
    {
        lock (_gate)
        {
            var all = Load();
            var current = all.TryGetValue(key, out var state) ? state : LoginAttemptState.None;
            var updated = current with { FailedAttempts = current.FailedAttempts + 1 };
            all[key] = updated;
            Save(all);
            return updated;
        }
    }

    public void MarkLocked(string key, DateTimeOffset lockedAt, int? archivedOdooUserId)
    {
        lock (_gate)
        {
            var all = Load();
            var current = all.TryGetValue(key, out var state) ? state : LoginAttemptState.None;
            all[key] = current with { LockedAt = lockedAt, ArchivedOdooUserId = archivedOdooUserId ?? current.ArchivedOdooUserId };
            Save(all);
        }
    }

    public LoginAttemptState? Remove(string key)
    {
        lock (_gate)
        {
            var all = Load();
            if (!all.Remove(key, out var previous))
                return null;
            Save(all);
            return previous;
        }
    }

    private Dictionary<string, LoginAttemptState> Load()
    {
        if (!File.Exists(Path))
            return new(StringComparer.Ordinal);
        using var stream = File.OpenRead(Path);
        return JsonSerializer.Deserialize<Dictionary<string, LoginAttemptState>>(stream, Json) is { } data
            ? new(data, StringComparer.Ordinal)
            : new(StringComparer.Ordinal);
    }

    private void Save(Dictionary<string, LoginAttemptState> all)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(all, Json));
        File.Move(temp, Path, overwrite: true);
    }
}
