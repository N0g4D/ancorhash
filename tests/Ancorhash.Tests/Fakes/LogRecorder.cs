using System.Text;
using Microsoft.Extensions.Logging;

namespace Ancorhash.Tests.Fakes;

/// <summary>
/// Raccoglie tutto ciò che i logger scrivono, da più categorie: il messaggio
/// formattato, ogni valore strutturato, gli scope e le eccezioni. Serve a
/// verificare che un segreto non finisca nei log in nessuna forma.
/// </summary>
internal sealed class LogRecorder
{
    private readonly List<string> _entries = [];

    public IReadOnlyList<string> Entries
    {
        get
        {
            lock (_entries)
            {
                return [.. _entries];
            }
        }
    }

    /// <summary>Tutte le voci in un unico testo.</summary>
    public string Text => string.Join('\n', Entries);

    public ILogger<T> For<T>() => new RecordingLogger<T>(this);

    private void Add(string entry)
    {
        lock (_entries)
        {
            _entries.Add(entry);
        }
    }

    private sealed class RecordingLogger<T>(LogRecorder recorder) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            recorder.Add(Describe(state, $"scope: {state}"));
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var entry = Describe(state, $"{logLevel}: {formatter(state, exception)}");
            recorder.Add(exception is null ? entry : $"{entry}\n{exception}");
        }

        private static string Describe<TState>(TState state, string text)
        {
            var entry = new StringBuilder(text);
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
            {
                foreach (var (name, value) in values)
                {
                    entry.Append(" | ").Append(name).Append('=').Append(value);
                }
            }

            return entry.ToString();
        }
    }
}
