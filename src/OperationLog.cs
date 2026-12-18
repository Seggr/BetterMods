using System;
using System.Collections.Generic;

namespace BetterMods
{
    /// <summary>
    /// The log of one user-visible operation (a purge today; an install queue run could use it next): every
    /// line goes to the game's log exactly as before AND into a small in-memory buffer, so the log window
    /// (<see cref="Gui.GuiScreenBetterModsLog"/>) can show that operation's lines - with its errors marked -
    /// without parsing <c>client-main.log</c>.
    /// <para>
    /// Thread-safe: the purger logs from a worker thread while the window may be reading. The buffer is
    /// capped (<see cref="OperationLogRules.TrimToCap"/>, problems kept longest). <see cref="None"/> writes
    /// to the game log only, for callers that run without an operation. Never throws.
    /// </para>
    /// </summary>
    public sealed class OperationLog
    {
        /// <summary>Writes to the game log only; nothing is buffered.</summary>
        public static readonly OperationLog None = new OperationLog(null, buffered: false);

        private readonly object gate = new object();
        private readonly List<OperationLogLine> lines = new List<OperationLogLine>();
        private readonly bool buffered;
        private int errors;
        private int warnings;
        private int dropped;

        public OperationLog(string title) : this(title, buffered: true)
        {
        }

        private OperationLog(string title, bool buffered)
        {
            Title = string.IsNullOrWhiteSpace(title) ? "BetterMods" : title.Trim();
            Started = DateTime.Now;
            this.buffered = buffered;
        }

        /// <summary>What the operation was, for the window's title and the copied report's header.</summary>
        public string Title { get; }

        public DateTime Started { get; }

        public int ErrorCount
        {
            get { lock (gate) return errors; }
        }

        public int WarningCount
        {
            get { lock (gate) return warnings; }
        }

        /// <summary>Lines dropped by the cap (oldest information first).</summary>
        public int DroppedCount
        {
            get { lock (gate) return dropped; }
        }

        /// <summary>A copy of the lines as they are now.</summary>
        public List<OperationLogLine> Snapshot()
        {
            lock (gate) return new List<OperationLogLine>(lines);
        }

        /// <summary>A notification in the game log.</summary>
        public void Info(string text)
        {
            Safe(() => BetterModsModSystem.Logger?.Notification("{0}", text));
            Buffer(OperationLogLevel.Info, OperationLogRules.SplitMessage(text));
        }

        /// <summary>A warning in the game log, highlighted in the window.</summary>
        public void Warning(string text)
        {
            Safe(() => BetterModsModSystem.Logger?.Warning("{0}", text));
            Buffer(OperationLogLevel.Warning, OperationLogRules.SplitMessage(text));
        }

        /// <summary>An error in the game log, highlighted in the window.</summary>
        public void Error(string text)
        {
            Safe(() => BetterModsModSystem.Logger?.Error("{0}", text));
            Buffer(OperationLogLevel.Error, OperationLogRules.SplitMessage(text));
        }

        /// <summary>
        /// An error with its exception: the game log gets <paramref name="text"/> and the full exception (as
        /// before), the buffer the text, the exception's messages and the top of its stack trace.
        /// </summary>
        public void Error(string text, Exception e)
        {
            Safe(() => BetterModsModSystem.Logger?.Error("{0}", text));
            if (e != null) Safe(() => BetterModsModSystem.Logger?.Error(e));

            List<string> body = OperationLogRules.SplitMessage(text);
            body.AddRange(OperationLogRules.ExceptionLines(e));
            Buffer(OperationLogLevel.Error, body);
        }

        private void Buffer(OperationLogLevel level, List<string> texts)
        {
            if (!buffered || texts == null || texts.Count == 0) return;

            try
            {
                DateTime now = DateTime.Now;
                lock (gate)
                {
                    foreach (string text in texts) lines.Add(new OperationLogLine { Time = now, Level = level, Text = text });

                    if (level == OperationLogLevel.Error) errors++;
                    else if (level == OperationLogLevel.Warning) warnings++;

                    dropped += OperationLogRules.TrimToCap(lines);
                }
            }
            catch (Exception)
            {
                // A log that cannot buffer must never break what it is logging.
            }
        }

        private static void Safe(Action write)
        {
            try
            {
                write();
            }
            catch (Exception)
            {
                // Same: the game log is best effort here.
            }
        }
    }
}
