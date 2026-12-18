using System;
using System.Collections.Generic;
using BetterMods.Localization;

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

        /// <summary>The same messages in English, for the copied report. Capped by the same rule.</summary>
        private readonly List<OperationLogLine> englishLines = new List<OperationLogLine>();

        private readonly bool buffered;
        private int errors;
        private int warnings;
        private int dropped;

        public OperationLog(TrMessage title) : this(title, buffered: true)
        {
        }

        private OperationLog(TrMessage title, bool buffered)
        {
            Title = string.IsNullOrWhiteSpace(title?.Local) ? TrMessage.Raw("BetterMods") : title;
            Started = DateTime.Now;
            this.buffered = buffered;
        }

        /// <summary>What the operation was, for the window's title and (in English) the copied report's header.</summary>
        public TrMessage Title { get; }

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

        /// <summary>A copy of the lines as they are now, for the screen: in the player's language where there is one.</summary>
        public List<OperationLogLine> Snapshot()
        {
            lock (gate) return new List<OperationLogLine>(lines);
        }

        /// <summary><see cref="Snapshot"/> in English, for anything that leaves the game (the copied report).</summary>
        public List<OperationLogLine> SnapshotEnglish()
        {
            lock (gate) return new List<OperationLogLine>(englishLines);
        }

        /// <summary>A notification in the game log.</summary>
        public void Info(string text)
        {
            Safe(() => BetterModsModSystem.Logger?.Notification("{0}", text));
            Buffer(OperationLogLevel.Info, OperationLogRules.SplitMessage(text));
        }

        /// <summary><see cref="Info(string)"/> in both languages: English in the game log, the player's in the window. With the log prefix.</summary>
        public void Info(TrMessage message)
        {
            Safe(() => BetterModsModSystem.Logger?.Notification("{0}", message?.English));
            Buffer(OperationLogLevel.Info, OperationLogRules.SplitMessage(message?.Local), OperationLogRules.SplitMessage(message?.English));
        }

        /// <summary>A warning in the game log, highlighted in the window.</summary>
        public void Warning(string text)
        {
            Safe(() => BetterModsModSystem.Logger?.Warning("{0}", text));
            Buffer(OperationLogLevel.Warning, OperationLogRules.SplitMessage(text));
        }

        /// <summary><see cref="Warning(string)"/> in both languages: English in the game log, the player's in the window. With the log prefix.</summary>
        public void Warning(TrMessage message)
        {
            Safe(() => BetterModsModSystem.Logger?.Warning("{0}", message?.English));
            Buffer(OperationLogLevel.Warning, OperationLogRules.SplitMessage(message?.Local), OperationLogRules.SplitMessage(message?.English));
        }

        /// <summary>An error in the game log, highlighted in the window.</summary>
        public void Error(string text)
        {
            Safe(() => BetterModsModSystem.Logger?.Error("{0}", text));
            Buffer(OperationLogLevel.Error, OperationLogRules.SplitMessage(text));
        }

        /// <summary><see cref="Error(string)"/> in both languages: English in the game log, the player's in the window. With the log prefix.</summary>
        public void Error(TrMessage message)
        {
            Safe(() => BetterModsModSystem.Logger?.Error("{0}", message?.English));
            Buffer(OperationLogLevel.Error, OperationLogRules.SplitMessage(message?.Local), OperationLogRules.SplitMessage(message?.English));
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

        /// <summary><see cref="Error(string, Exception)"/> in both languages. The exception's own lines are the same in both.</summary>
        public void Error(TrMessage message, Exception e)
        {
            Safe(() => BetterModsModSystem.Logger?.Error("{0}", message?.English));
            if (e != null) Safe(() => BetterModsModSystem.Logger?.Error(e));

            List<string> exception = OperationLogRules.ExceptionLines(e);
            List<string> local = OperationLogRules.SplitMessage(message?.Local);
            List<string> english = OperationLogRules.SplitMessage(message?.English);
            local.AddRange(exception);
            english.AddRange(exception);
            Buffer(OperationLogLevel.Error, local, english);
        }

        private void Buffer(OperationLogLevel level, List<string> texts) => Buffer(level, texts, texts);

        private void Buffer(OperationLogLevel level, List<string> texts, List<string> english)
        {
            if (!buffered || texts == null || texts.Count == 0) return;

            try
            {
                DateTime now = DateTime.Now;
                lock (gate)
                {
                    foreach (string text in texts) lines.Add(new OperationLogLine { Time = now, Level = level, Text = text });
                    foreach (string text in english) englishLines.Add(new OperationLogLine { Time = now, Level = level, Text = text });

                    if (level == OperationLogLevel.Error) errors++;
                    else if (level == OperationLogLevel.Warning) warnings++;

                    dropped += OperationLogRules.TrimToCap(lines);
                    OperationLogRules.TrimToCap(englishLines);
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
