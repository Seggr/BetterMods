using System;
using System.Collections.Generic;

namespace BetterMods.Licensing
{
    /// <summary>The answers to one request.</summary>
    internal sealed class LicenseOutcome
    {
        /// <summary>Closed before every license was answered. What was accepted until then is recorded.</summary>
        public bool Cancelled;

        /// <summary>The prompt never came up: something else had the screen.</summary>
        public bool NotShown;

        public readonly List<LicenseInfo> Declined = new List<LicenseInfo>();

        /// <summary>Their prompts could not be shown, so they are not held back, and not asked about again right away.</summary>
        public readonly List<LicenseInfo> Unasked = new List<LicenseInfo>();

        /// <summary>The ids of the mods that go off with the declined ones, because they need them.</summary>
        public readonly HashSet<string> AlsoOff = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Every license was accepted, or could not be asked about.</summary>
        public bool AllAllowed => !Cancelled && Declined.Count == 0;

        public bool IsDeclined(string modId) => Declined.Exists(info => string.Equals(info.ModId, modId, StringComparison.OrdinalIgnoreCase));

        /// <summary>Whether the answers mean that this mod is not used.</summary>
        public bool IsOff(string modId) => IsDeclined(modId) || (modId != null && AlsoOff.Contains(modId));

        /// <summary>
        /// Whether exactly the mods the prompts named went off because of the declined ones. They were named when
        /// the question was asked; mods can be added or removed until it is answered.
        /// </summary>
        public bool Named(IEnumerable<LicensedCopy> dependents)
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (LicensedCopy copy in dependents) ids.Add(copy.ModId);
            return AlsoOff.SetEquals(ids);
        }
    }

    /// <summary>Some licenses to ask about, and what happens with the answers.</summary>
    internal sealed class LicenseRequest
    {
        public LicenseRequest(LicensePromptKind kind, List<LicenseInfo> items, bool inWorld, LicenseDeclinePlanner planner, Action<LicenseOutcome> done)
        {
            Kind = kind;
            Items = items;
            Total = items.Count;
            InWorld = inWorld;
            Planner = planner;
            Done = done;
        }

        public LicensePromptKind Kind { get; }

        /// <summary>Those still to answer; the first one is next.</summary>
        public List<LicenseInfo> Items { get; }

        public int Total { get; }

        /// <summary>Asked while a world was open.</summary>
        public bool InWorld { get; }

        /// <summary>What declining switches off with it, or null where it switches nothing off.</summary>
        public LicenseDeclinePlanner Planner { get; }

        public LicenseOutcome Outcome { get; } = new LicenseOutcome();

        public Action<LicenseOutcome> Done { get; }

        /// <summary>The copies that declining the next license takes along, besides those already lost to an earlier answer.</summary>
        public List<LicensedCopy> DependentsOfNext()
        {
            if (Planner == null || Items.Count == 0) return new List<LicensedCopy>();

            List<LicenseInfo> declined = new List<LicenseInfo>(Outcome.Declined) { Items[0] };
            return Planner.Plan(declined).Dependents.FindAll(copy => !Outcome.AlsoOff.Contains(copy.ModId));
        }
    }

    /// <summary>Whether the prompts of a request can come up now.</summary>
    internal enum LicenseShow
    {
        Now,

        /// <summary>Something else has the player's attention.</summary>
        Later,

        /// <summary>What it is about is gone.</summary>
        Never
    }

    /// <summary>
    /// Which license is asked about next, and what each answer does to the request it belongs to. The windows
    /// are <see cref="LicensePrompts"/>' business. Pure: no game types, no clock, one thread.
    /// <para>
    /// Every method that ends requests returns them, for the caller to report - once its windows are closed, as
    /// a report may lead to the next question.
    /// </para>
    /// </summary>
    internal sealed class LicenseQueue
    {
        private readonly Func<LicenseInfo, bool> mustAsk;

        /// <summary>The others first, then the installs, which can wait for hours.</summary>
        private readonly List<LicenseRequest> waiting = new List<LicenseRequest>();

        /// <summary>Installs answered since their prompts last ran out, for "2 of 5".</summary>
        private int installsAnswered;

        /// <param name="mustAsk">Whether a license still needs an answer: it may have been accepted meanwhile.</param>
        public LicenseQueue(Func<LicenseInfo, bool> mustAsk)
        {
            this.mustAsk = mustAsk;
        }

        /// <summary>The request being answered, or null.</summary>
        public LicenseRequest Current { get; private set; }

        public bool HasWaiting => waiting.Count > 0;

        /// <summary>
        /// Adds a request. The start of a world or a join replaces whatever question was still open: the player
        /// has moved on from it. Only an install keeps waiting: the player has not answered it.
        /// </summary>
        public List<LicenseRequest> Add(LicenseRequest request)
        {
            List<LicenseRequest> ended = new List<LicenseRequest>();
            if (request.Kind == LicensePromptKind.WorldStart || request.Kind == LicensePromptKind.ServerJoin)
            {
                ended.AddRange(CancelWaiting(_ => true));
                ended.AddRange(PutAway());
            }

            if (request.Kind == LicensePromptKind.Install) waiting.Add(request);
            else waiting.Insert(FirstInstall(), request);
            return ended;
        }

        /// <summary>
        /// The window of <see cref="Current"/> disappeared without an answer: another screen took its place, or
        /// the world it was in is being left. An install asks again as soon as it can.
        /// </summary>
        public List<LicenseRequest> PutAway()
        {
            List<LicenseRequest> ended = new List<LicenseRequest>();
            LicenseRequest request = Current;
            Current = null;
            if (request == null) return ended;

            if (request.Kind == LicensePromptKind.Install)
            {
                waiting.Insert(FirstInstall(), request);
                return ended;
            }

            request.Outcome.Cancelled = true;
            ended.Add(request);
            return ended;
        }

        /// <summary>The open world is being left: what was asked because of it is over.</summary>
        public List<LicenseRequest> LeaveWorld() => CancelWaiting(request => request.InWorld);

        /// <summary>Nobody may wait for a prompt that cannot come: they all go ahead, unrecorded.</summary>
        public List<LicenseRequest> LetAllThrough()
        {
            List<LicenseRequest> ended = new List<LicenseRequest>(waiting);
            waiting.Clear();
            if (Current != null) ended.Insert(0, Current);
            Current = null;

            foreach (LicenseRequest request in ended)
            {
                request.Outcome.Unasked.AddRange(request.Items);
                request.Items.Clear();
            }

            return ended;
        }

        /// <summary>
        /// Makes the first request that can be shown the <see cref="Current"/> one, unless there is one. Returns
        /// those that turned out to need no answer, or can never be shown.
        /// </summary>
        public List<LicenseRequest> Next(Func<LicenseRequest, LicenseShow> canShow)
        {
            List<LicenseRequest> ended = new List<LicenseRequest>();
            if (Current != null) return ended;

            foreach (LicenseRequest request in waiting.ToArray())
            {
                SkipSettled(request);
                if (request.Items.Count > 0)
                {
                    LicenseShow show = canShow(request);
                    if (show == LicenseShow.Later) continue;
                    if (show == LicenseShow.Never)
                    {
                        request.Outcome.Cancelled = request.Outcome.NotShown = true;
                        request.Items.Clear();
                    }
                }

                waiting.Remove(request);
                if (request.Items.Count == 0)
                {
                    ended.Add(request);
                    continue;
                }

                Current = request;
                break;
            }

            return ended;
        }

        /// <summary>The license to show now, or null when the current request has none left.</summary>
        public LicenseInfo NextItem()
        {
            if (Current == null) return null;

            SkipSettled(Current);
            return Current.Items.Count > 0 ? Current.Items[0] : null;
        }

        /// <summary>Which one of how many it is. The waiting installs count as one series.</summary>
        public (int Number, int Total) Position()
        {
            if (Current.Kind != LicensePromptKind.Install) return (Current.Total - Current.Items.Count + 1, Current.Total);

            int number = installsAnswered + 1;
            return (number, number + waiting.FindAll(IsInstall).Count);
        }

        /// <summary>
        /// The player's answer to the license shown. True when the current request has all it needs, for
        /// <see cref="Finish"/>.
        /// </summary>
        public bool Answer(LicenseAnswer answer)
        {
            LicenseRequest request = Current;
            if (request.Kind == LicensePromptKind.Install) installsAnswered++;

            if (answer == LicenseAnswer.Closed)
            {
                request.Outcome.Cancelled = true;
            }
            else if (answer == LicenseAnswer.Decline)
            {
                foreach (LicensedCopy copy in request.DependentsOfNext()) request.Outcome.AlsoOff.Add(copy.ModId);
                request.Outcome.Declined.Add(request.Items[0]);

                // One is enough not to join.
                if (request.Kind == LicensePromptKind.ServerJoin) request.Outcome.Cancelled = true;
            }

            request.Items.RemoveAt(0);
            return request.Outcome.Cancelled || request.Items.Count == 0;
        }

        /// <summary>The license could not be shown. It is let through, unrecorded.</summary>
        public void SkipUnshown()
        {
            Current.Outcome.Unasked.Add(Current.Items[0]);
            Current.Items.RemoveAt(0);
        }

        /// <summary>Ends the current request and returns it.</summary>
        public LicenseRequest Finish()
        {
            LicenseRequest request = Current;
            Current = null;
            if (!waiting.Exists(IsInstall)) installsAnswered = 0;
            return request;
        }

        /// <summary>Accepted meanwhile - for another mod file, or by the request before - or going off anyway.</summary>
        private void SkipSettled(LicenseRequest request)
        {
            while (request.Items.Count > 0 && (request.Outcome.AlsoOff.Contains(request.Items[0].ModId ?? "") || !mustAsk(request.Items[0])))
            {
                request.Items.RemoveAt(0);
            }
        }

        private List<LicenseRequest> CancelWaiting(Predicate<LicenseRequest> which)
        {
            List<LicenseRequest> ended = waiting.FindAll(request => !IsInstall(request) && which(request));
            foreach (LicenseRequest request in ended)
            {
                waiting.Remove(request);
                request.Outcome.Cancelled = true;
            }

            return ended;
        }

        private int FirstInstall()
        {
            int index = waiting.FindIndex(IsInstall);
            return index < 0 ? waiting.Count : index;
        }

        private static bool IsInstall(LicenseRequest request) => request.Kind == LicensePromptKind.Install;
    }

    /// <summary>
    /// Asks until nothing is left to ask. Between the question and the answer a mod can be copied in or change:
    /// what would be loaded is therefore looked up again after every round. Pure.
    /// </summary>
    internal static class LicenseRounds
    {
        /// <summary>
        /// True when nothing is open: go ahead. False: the player is being asked, and
        /// <paramref name="goOn"/> runs once nothing is open any more.
        /// </summary>
        /// <param name="open">The licenses that have to be accepted, as things are now.</param>
        /// <param name="ask">Asks for some, and calls back with the answers.</param>
        /// <param name="act">Acts on them; false ends it, without <paramref name="goOn"/>.</param>
        /// <param name="goOn">What was waiting for the answers.</param>
        public static bool Settle(Func<List<LicenseInfo>> open, Action<List<LicenseInfo>, Action<LicenseOutcome>> ask,
            Func<LicenseOutcome, bool> act, Action goOn)
        {
            return Settle(open, ask, act, goOn, new List<LicenseInfo>());
        }

        /// <param name="unasked">Those that could not be shown. They stay open, and would be asked about for ever.</param>
        private static bool Settle(Func<List<LicenseInfo>> open, Action<List<LicenseInfo>, Action<LicenseOutcome>> ask,
            Func<LicenseOutcome, bool> act, Action goOn, List<LicenseInfo> unasked)
        {
            List<LicenseInfo> pending = open().FindAll(info => !unasked.Exists(other => IsSame(info, other)));
            if (pending.Count == 0) return true;

            ask(pending, outcome =>
            {
                if (!act(outcome)) return;

                unasked.AddRange(outcome.Unasked);
                if (Settle(open, ask, act, goOn, unasked)) goOn();
            });
            return false;
        }

        /// <summary>
        /// The answers to the licenses of a profile that is about to be applied: the declined mods, and those that
        /// need them, are switched off in it first.
        /// </summary>
        /// <param name="outcome">The answers. Closing the question applies nothing.</param>
        /// <param name="planner">What declining switches off.</param>
        /// <param name="store">Writes the selections into the profile; says for each whether it is in there.</param>
        /// <param name="apply">Applies the profile.</param>
        /// <param name="refused">Runs instead when one could not be written: the profile would switch a declined mod on.</param>
        public static void Apply(LicenseOutcome outcome, LicenseDeclinePlanner planner,
            Func<List<KeyValuePair<List<string>, string>>, List<bool>> store, Action apply, Action refused)
        {
            if (outcome.Cancelled) return;

            if (outcome.Declined.Count > 0 && !store(planner.Plan(outcome.Declined).Selections).TrueForAll(held => held)) refused();
            else apply();
        }

        private static bool IsSame(LicenseInfo a, LicenseInfo b)
        {
            return string.Equals(a.ModId, b.ModId, StringComparison.OrdinalIgnoreCase) && a.Fingerprint == b.Fingerprint;
        }
    }
}
