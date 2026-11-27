using System.Text.Json;
using System.Collections.Concurrent;
using System.Diagnostics;
using AtomSSH.Core.Results;

namespace AtomSSH.Infrastructure.Storage;

internal sealed class JsonFileStore<T>
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.General)
    {
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly SemaphoreSlim _gate;
    private readonly int _schemaVersion;
    private readonly Func<JsonElement?, int, CancellationToken, ValueTask<OperationResult<T>>>? _decode;

    public JsonFileStore(string filePath, int schemaVersion = 1,
        Func<JsonElement?, int, CancellationToken, ValueTask<OperationResult<T>>>? decode = null)
    {
        _filePath = Path.GetFullPath(filePath);
        _gate = Gates.GetOrAdd(_filePath, _ => new SemaphoreSlim(1, 1));
        _schemaVersion = schemaVersion;
        _decode = decode;
    }

    public async Task<OperationResult<T>> ReadAsync(T defaultValue, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadUnlockedAsync(defaultValue, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> WriteAsync(T value, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var writer = await AcquireWriterAsync(cancellationToken).ConfigureAwait(false);
            return await WriteUnlockedAsync(value, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Failure(new SshError(SshErrorKind.Configuration, "Could not acquire the configuration file for writing."));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<OperationResult> UpdateAsync(
        T defaultValue,
        Func<T, OperationResult<T>> update,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var writer = await AcquireWriterAsync(cancellationToken).ConfigureAwait(false);
            var current = await ReadUnlockedAsync(defaultValue, cancellationToken).ConfigureAwait(false);
            if (!current.Succeeded)
            {
                return OperationResult.Failure(current.Error!);
            }

            var updated = update(current.Value!);
            if (!updated.Succeeded)
            {
                return OperationResult.Failure(updated.Error!);
            }

            return await WriteUnlockedAsync(updated.Value!, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OperationResult.Failure(new SshError(SshErrorKind.Configuration, "Could not acquire the configuration file for writing."));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<OperationResult<T>> ReadUnlockedAsync(T defaultValue, CancellationToken cancellationToken)
    {
        try
        {
            FileStream input;
            try { input = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return _decode is null ? OperationResult<T>.Success(defaultValue)
                    : await _decode(null, 0, cancellationToken).ConfigureAwait(false);
            }

            await using var stream = input;
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            var data = document.RootElement;
            int version = 0;
            if (data.ValueKind == JsonValueKind.Object &&
                (data.TryGetProperty("SchemaVersion", out var schema) || data.TryGetProperty("schemaVersion", out schema)))
            {
                if (schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out version) || version < 1 || version > _schemaVersion)
                    return OperationResult<T>.Failure(new(SshErrorKind.Configuration, "Unsupported configuration schema version.", _filePath));
                if (!data.TryGetProperty("Data", out var payload) && !data.TryGetProperty("data", out payload))
                    return OperationResult<T>.Failure(new(SshErrorKind.Configuration, "Missing configuration data.", _filePath));
                data = payload;
            }
            return _decode is null ? OperationResult<T>.Success(data.Deserialize<T>(SerializerOptions) ?? defaultValue)
                : await _decode(data, version, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException exception)
        {
            return OperationResult<T>.Failure(new SshError(
                SshErrorKind.Configuration,
                "AtomSSH configuration file is invalid JSON.",
                $"{_filePath}: {exception.Message}"));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return OperationResult<T>.Failure(new SshError(
                SshErrorKind.Configuration,
                "AtomSSH configuration file could not be read.",
                $"{_filePath}: {exception.Message}"));
        }
    }

    private async Task<FileStream> AcquireWriterAsync(CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(_filePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 11 or 32 or 33 && elapsed.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(30, token).ConfigureAwait(false);
            }
        }
    }

    private async Task<OperationResult> WriteUnlockedAsync(T value, CancellationToken cancellationToken)
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = _filePath + ".tmp";
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(
                        stream,
                        new JsonFileEnvelope<T>(_schemaVersion, value),
                        SerializerOptions,
                        cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(tempPath, _filePath, overwrite: true);
            return OperationResult.Success();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return OperationResult.Failure(new SshError(
                SshErrorKind.Configuration,
                "AtomSSH configuration file could not be written.",
                $"{_filePath}: {exception.Message}"));
        }
    }

    private sealed record JsonFileEnvelope<TData>(int SchemaVersion, TData Data);
}
