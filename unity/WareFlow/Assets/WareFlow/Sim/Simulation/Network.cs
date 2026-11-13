using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim
{
    public sealed class NetworkResult
    {
        public bool ok;
        public string message;
    }

    /// <summary>
    /// Network (the original `simulation/Network.ts`): every open site, simulated together. Each site is its own
    /// Simulation; the network steps all of them in lockstep with the same fixed tick, so the site on screen and the ones
    /// in the background share one clock and one game speed.
    ///
    /// The company is shared: cash and reputation are handed from site to site like a baton during a tick (each site
    /// starts its tick with the value the previous one ended with), then copied to every site; all sites hold the same
    /// `progress` object. Anything that changed a site's cash or reputation between ticks is folded into the company total
    /// first. Only the site on screen sends sounds and effects to the UI; serious problems, contract news and new decisions
    /// at the others are forwarded as alerts naming the site, and a decision there waits for the player.
    ///
    /// Career goals, the daily target, achievements, the peak season, the network level and the credit line belong to the
    /// company too: the network checks them once a sim second and raises their notices through the site on screen.
    /// </summary>
    public sealed partial class Network
    {
        /// <summary>Minimum sim seconds between forwarded warnings from the same background site.</summary>
        const double ALERT_GAP = 90;
        /// <summary>The second credit alert comes once this much of the line is left (cash below −$10,000).</summary>
        const double CREDIT_ALERT_LEFT = 5000;
        /// <summary>Cash has to climb this far back over a credit threshold before dropping under it again is news.</summary>
        const double CREDIT_ALERT_MARGIN = 1000;
        /// <summary>Any faster speed runs at this one while a decision is open on screen.</summary>
        public const int FAST_FORWARD_DECISION_SPEED = 2;

        /// <summary>Told when an achievement is earned (the desktop app hands it to Steam); null in the simulation's own tests.</summary>
        public static Action<string> onAchievement;

        /// <summary>How far into the credit line the company is: 0 in the black, 1 overdrawn, 2 close to the limit.</summary>
        static int CreditBand(double cash, double limit, double margin = 0) => cash >= margin ? 0 : cash - limit >= CREDIT_ALERT_LEFT + margin ? 1 : 2;

        /// <summary>Real seconds a decision has left at this speed (the eased one above 2×; paused counts as 1×).</summary>
        public static double RealSecondsLeft(double simSeconds, int speed) => Math.Ceiling(simSeconds / Math.Max(1, Math.Min(speed, FAST_FORWARD_DECISION_SPEED)));

        public readonly Dictionary<string, Simulation> sites = new Dictionary<string, Simulation>();
        public string activeId;
        /// <summary>0 (paused), 1, 2, 4 or 8.</summary>
        public int speed = 1;
        /// <summary>Interpolation factor between the last two ticks (all sites tick together).</summary>
        public double alpha = 1;
        /// <summary>Shared progress record (the same object sits in every site's state).</summary>
        public Progress progress;
        double acc;
        readonly Dictionary<string, double> lastAlert = new Dictionary<string, double>();
        /// <summary>Decisions at background sites already announced (one notice each).</summary>
        readonly Dictionary<string, HashSet<string>> seenDecisions = new Dictionary<string, HashSet<string>>();
        /// <summary>CreditBand as last alerted, so each crossing is told once (a save loaded in debt is not a crossing).</summary>
        int creditAlerted;
        /// <summary>Company cash and reputation as last copied to every site.</summary>
        double cash;
        double rep;
        /// <summary>
        /// Settings → Rescue loan (LOAN), which the game keeps in step with the player's setting: on, the first fall below
        /// the credit line in a career brings the bank's loan instead of the end. Off unless the game turns it on.
        /// </summary>
        public bool rescueLoan;

        public Network(IList<GameState> states, string activeId = null)
        {
            if (states.Count == 0) throw new ArgumentException("A network needs at least one site.");
            foreach (var st in states)
            {
                string id = Sites.IsSiteId(st.siteId) ? st.siteId : "southfield";
                st.siteId = id;
                sites[id] = new Simulation(st);
            }
            this.activeId = Sites.IsSiteId(activeId) && sites.ContainsKey(activeId) ? activeId : Order().At(0) ?? "southfield";
            creditAlerted = CreditBand(Active.state.economy.cash, Helpers.CreditLimit(Active.state));
            // one progress record for the company: the most advanced of the saved copies, marked if any copy is
            var best = states[0];
            foreach (var b in states) if (b.progress.xp > best.progress.xp) best = b;
            int level = int.MinValue;
            bool dev = false;
            foreach (var x in states)
            {
                level = Math.Max(level, x.progress.level);
                dev |= x.progress.devToolsUsed;
            }
            progress = Json.Parse<Progress>(Json.Stringify(best.progress));
            progress.level = level;
            progress.devToolsUsed = dev;
            foreach (var st in states) st.progress = progress;
            // a career from before goals: what it has already done counts, without a burst of rewards
            if (progress.goals == null)
            {
                progress.goals = Goals.GoalsMet(states, progress);
                // a copy: CheckGoals adds to goals
                progress.goalsCarried = new List<string>(progress.goals);
            }
            // a daily target that does not read right is set afresh
            var daily = Daily.ReadDaily(progress.daily);
            progress.daily = daily;
            // a career from before warehouse sizes: its buildings are already as big as growing makes them, so the growth
            // goals count as met (unpaid), like goals met before goals existed
            if (states.Any(st => st.building == null))
            {
                var goals = progress.goals ??= new List<string>();
                foreach (var id in Goals.GROWTH_GOALS)
                {
                    if (goals.Contains(id)) continue;
                    goals.Add(id);
                    (progress.goalsCarried ??= new List<string>()).Add(id);
                }
            }
            // a career from before the national stage's goals chapter (round 8) that is past level 5 already: what it has
            // done counts, without a burst of rewards
            if (progress.nation == null && progress.level >= Goals.NATION_LEVEL) OpenNation(true);
            Spread(Active.state);
        }

        /// <summary>Open sites in network order (WH-01 first).</summary>
        public List<string> Order()
        {
            var o = new List<string>();
            foreach (var s in Sites.SITES) if (sites.ContainsKey(s.id)) o.Add(s.id);
            return o;
        }

        public Simulation Active => sites[activeId];

        /// <summary>
        /// The seed the career began with: its first site's (WH-01). A site opened later takes a seed made from the one on
        /// screen then, so the site on screen's own seed would not start this career again.
        /// </summary>
        public int CareerSeed
        {
            get
            {
                var order = Order();
                return order.Count > 0 ? sites[order[0]].state.seed : Active.state.seed;
            }
        }

        public List<GameState> States
        {
            get
            {
                var o = new List<GameState>();
                foreach (var id in Order()) o.Add(sites[id].state);
                return o;
            }
        }

        public bool GameOver
        {
            get
            {
                foreach (var sim in sites.Values) if (sim.state.gameOver) return true;
                return false;
            }
        }

        /// <summary>Copy the company values from one site's state to every other site.</summary>
        public void Spread(GameState from)
        {
            foreach (var sim in sites.Values)
            {
                var s = sim.state;
                s.progress = progress;
                if (s == from) continue;
                s.economy.cash = from.economy.cash;
                s.reputation = from.reputation;
                if (from.gameOver) s.gameOver = true;
            }
            cash = from.economy.cash;
            rep = from.reputation;
        }

        /// <summary>Fold changes made at any site since the last spread into one company total.</summary>
        void Settle()
        {
            double c = cash;
            double r = rep;
            foreach (var sim in sites.Values)
            {
                c += sim.state.economy.cash - cash;
                r += sim.state.reputation - rep;
            }
            r = Math.Max(0, Math.Min(100, r));
            foreach (var sim in sites.Values)
            {
                sim.state.economy.cash = c;
                sim.state.reputation = r;
            }
            cash = c;
            rep = r;
        }

        /// <summary>Advance by a real-time delta (seconds); returns the number of ticks run.</summary>
        public int Advance(double realDt)
        {
            double dt = Math.Min(Math.Max(realDt, 0), MAX_FRAME_DT);
            if (speed == 0 || GameOver)
            {
                SetAlpha(1);
                return 0;
            }
            acc += dt * EffectiveSpeed();
            int n = 0;
            while (acc >= TICK && n < MAX_TICKS_PER_FRAME)
            {
                Tick();
                acc -= TICK;
                n++;
            }
            if (n >= MAX_TICKS_PER_FRAME && acc > TICK) acc = 0;
            SetAlpha(Math.Min(1, acc / TICK));
            return n;
        }

        /// <summary>The site on screen is waiting for the player to decide something.</summary>
        public bool DecisionOpen => Active.state.events.Any(e => !e.resolved);

        /// <summary>Speed the clock really runs at: 4× and 8× ease to 2× while the site on screen waits for a decision.</summary>
        public int EffectiveSpeed() => speed > FAST_FORWARD_DECISION_SPEED && DecisionOpen ? FAST_FORWARD_DECISION_SPEED : speed;

        void SetAlpha(double a)
        {
            alpha = a;
            foreach (var sim in sites.Values) sim.alpha = a;
        }

        /// <summary>One fixed tick for every site, passing the company cash and reputation along.</summary>
        public void Tick()
        {
            Settle();
            int level = progress.level;
            var lead = Active.state;
            foreach (var id in Order())
            {
                var sim = sites[id];
                var s = sim.state;
                s.rescueLoanOn = rescueLoan;
                if (s != lead)
                {
                    s.economy.cash = lead.economy.cash;
                    s.reputation = lead.reputation;
                    if (lead.gameOver) s.gameOver = true;
                }
                // a decision at a site not on screen waits for the player: its timer moves with the clock, and so does the
                // gap before the next event there
                if (id != activeId)
                {
                    bool held = false;
                    foreach (var e in s.events)
                    {
                        if (e.resolved) continue;
                        e.createdAt += TICK;
                        e.expiresAt += TICK;
                        held = true;
                    }
                    if (held) s.scheduler.nextEventAt += TICK;
                }
                sim.Tick();
                lead = s;
            }
            Spread(lead);
            if (progress.level > level) AnnounceLevel();
            long t = lead.tick % 30;
            if (t == 3) CheckCash();
            if (t == 5) CheckCredit();
            if (t == 11) CheckPeak();
            if (t == 17) CheckGoals();
            if (t == 23) CheckDaily();
            if (t == 27) CheckLoan();
            if (t == 29) CheckAchievements();
            CheckElements(t);
            CheckProgression8(t);
        }

        /// <summary>
        /// The rescue loan's repayments (LOAN): once a new day has begun, LOAN.repayShare of each closed day's revenue across
        /// the company goes to the bank until the loan is repaid, never taking the account below zero (a day that closed in
        /// the red repays only what is in hand). Told as a record in the bell, and once repaid as a notice.
        /// </summary>
        public void CheckLoan()
        {
            var loan = progress.loan;
            var lead = Active.state;
            if (loan == null || loan.owed <= 0 || lead.gameOver) return;
            int last = lead.day - 1;
            if (last <= loan.repaidThrough) return;
            double revenue = 0;
            foreach (var st in States)
                foreach (var d in st.economy.days)
                    if (d.day > loan.repaidThrough && d.day <= last) revenue += d.revenue;
            loan.repaidThrough = last;
            double pay = Math.Min(loan.owed, JsMath.Round(revenue * LOAN.repayShare));
            pay = Math.Min(pay, Math.Max(0, Math.Floor(lead.economy.cash)));
            if (pay <= 0) return;
            var ctx = LeadContext();
            lead.economy.cash -= pay;
            loan.owed = JsMath.Round(loan.owed - pay);
            Helpers.AddLedger(ctx, LedgerKind.loan, -pay, "Rescue loan repayment");
            if (loan.owed <= 0)
            {
                loan.owed = 0;
                Helpers.Notify(ctx, NotificationSeverity.success, "Rescue loan repaid", $"The last {Format.FmtMoney(pay)} went to the bank: the {Format.FmtMoney(loan.total)} is paid off.", null, true, NotificationLink.performance);
            }
            else Helpers.Record(ctx, NotificationSeverity.info, "Rescue loan repayment", $"{Format.FmtMoney(pay)} of day {last}'s takings to the bank; {Format.FmtMoney(loan.owed)} still owed.", null, NotificationLink.performance);
            Settle();
        }

        SimContext LeadContext() => SimContext.Make(Active.state, Active.effects, TICK);

        /// <summary>
        /// Achievements, told through the site on screen and handed to the desktop app for Steam. A career that has used the
        /// developer tools earns none; a career from before achievements gets the ones it has already earned quietly.
        /// </summary>
        public void CheckAchievements()
        {
            var lead = Active.state;
            if (lead.gameOver || lead.tutorial.active || progress.devToolsUsed) return;
            // a challenge career earns none (Config/Challenges)
            if (progress.challenge != null) return;
            bool first = progress.achievements == null;
            var earned = progress.achievements ??= new List<AchievementRecord>();
            var have = new HashSet<string>();
            foreach (var a in earned) have.Add(a.id);
            if (have.Count >= Achievements.ACHIEVEMENTS.Count) return;
            var facts = Achievements.AchievementFactsOf(States, progress);
            var fresh = Achievements.ACHIEVEMENTS.Filter(a => !have.Contains(a.id) && a.done(facts));
            if (fresh.Count == 0) return;
            var ctx = LeadContext();
            foreach (var a in fresh)
            {
                earned.Add(new AchievementRecord { id = a.id, at = lead.time, day = lead.day });
                if (!first)
                {
                    Helpers.Notify(ctx, NotificationSeverity.success, $"Achievement: {a.title}", $"{a.detail} {earned.Count} of {Achievements.ACHIEVEMENTS.Count} earned.", null, true, NotificationLink.goals);
                    onAchievement?.Invoke(a.id);
                }
            }
            if (!first) ctx.fx.Add(new SoundEffect { id = SoundId.success });
        }

        /// <summary>
        /// The peak season, told through the site on screen: a notice a few days ahead, one when it begins, and when it is
        /// over a report of what the company moved in it, with every site's agency crews released.
        /// </summary>
        public void CheckPeak()
        {
            var lead = Active.state;
            if (lead.gameOver || lead.tutorial.active) return;
            var info = Peak.PeakInfoOf(lead.day);
            var p = progress.peak ??= new PeakNotices();
            var ctx = LeadContext();
            if (info.phase == PeakPhase.coming && p.announcedYear != info.year)
            {
                p.announcedYear = info.year;
                // from the second year on: heavier than the last, and a best to beat
                string heavier = info.year > 0 ? $" It is heavier than last year's{(p.best != null ? $", and your best score to beat is {p.best} shipments on time" : "")}." : "";
                Helpers.Notify(
                    ctx,
                    NotificationSeverity.info,
                    $"Peak season in {info.daysToStart} day{(info.daysToStart == 1 ? "" : "s")}",
                    $"For {Peak.PEAK.days} days from day {info.firstDay} ({Peak.PeakSpan()}) the post and parcel carriers book {Peak.PctMore(Peak.VolumeParcels(info.year))} more trucks and the other clients {Peak.PctMore(Peak.VolumeGoods(info.year))} more, and every pallet pays {Peak.PctMore(Peak.Pay(info.year))} more.{heavier} Agency crews can be taken on from the Overview page from now.",
                    null,
                    true);
            }
            else if (info.phase == PeakPhase.peak && p.startedYear != info.year)
            {
                p.startedYear = info.year;
                p.announcedYear = info.year;
                Helpers.Notify(ctx, NotificationSeverity.info, "Peak season has begun", $"{Peak.PEAK.days} days of extra trucks at {Peak.PctMore(Peak.Pay(info.year))} more a pallet. Keep the doors turning and the sort lanes clear; the Overview page keeps the score, and the share on time sets the grade.", null, true);
                ctx.fx.Add(new SoundEffect { id = SoundId.chime });
            }
            else if (info.phase == PeakPhase.none && p.startedYear != null && p.reportedYear != p.startedYear)
            {
                int year = p.startedYear.Value;
                p.reportedYear = year;
                // the days it ran that year (the records of the last fortnight cover them)
                int first = year * Peak.YEAR_DAYS + Peak.PEAK.startDoy;
                int last = first + Peak.PEAK.days - 1;
                int shipments = 0, late = 0;
                double revenue = 0;
                foreach (var st in States)
                    foreach (var d in st.economy.days)
                    {
                        if (d.day < first || d.day > last) continue;
                        shipments += d.shipments;
                        late += d.late;
                        revenue += d.revenue;
                    }
                int released = 0;
                foreach (var st in States)
                {
                    if ((st.staffing.agency ?? 0) == 0) continue;
                    released += st.staffing.agency.Value;
                    st.staffing.agency = 0;
                    StaffSystem.SyncRoster(st);
                }
                double onTime = shipments != 0 ? JsMath.Round(((shipments - late) / (double)shipments) * 100) : 100;
                // graded by the share on time, with a bonus for a good grade and a score (shipments on time) to beat next year
                string grade = Peak.GradeOf(shipments, late);
                int score = Math.Max(0, shipments - late);
                double bonus = Peak.GradeBonus(grade, revenue);
                int? oldBest = p.best;
                int? oldBestYear = p.bestYear;
                (p.history ??= new List<PeakRecord>()).Add(new PeakRecord { year = year, shipments = shipments, late = late, revenue = JsMath.Round(revenue), grade = grade, score = score, bonus = bonus });
                bool newBest = oldBest == null || score > oldBest.Value;
                if (newBest)
                {
                    p.best = score;
                    p.bestYear = year;
                }
                if (bonus > 0)
                {
                    lead.economy.cash += bonus;
                    Helpers.AddLedger(ctx, LedgerKind.revenue, bonus, $"Peak season bonus (grade {grade})");
                }
                string best = oldBest == null
                    ? $" Score {score} on time: the best to beat next year."
                    : newBest
                        ? $" Score {score} on time: a new best (it was {oldBest} in year {oldBestYear + 1})."
                        : $" Score {score} on time; your best is {oldBest} (year {oldBestYear + 1}).";
                Helpers.Notify(
                    ctx,
                    NotificationSeverity.success,
                    $"Peak season is over: grade {grade}",
                    $"{shipments} shipments in {Peak.PEAK.days} days, {Js.S(onTime)}% on time, {Format.FmtMoney(revenue)} of revenue.{best}{(bonus > 0 ? $" Grade bonus {Format.FmtMoney(bonus, true)}." : "")}{(released != 0 ? " The agency crews have been released: they go home at the end of their shift." : "")}",
                    null,
                    true,
                    NotificationLink.performance);
                ctx.fx.Add(new SoundEffect { id = SoundId.success });
                // into the company total now, as a goal's reward is
                if (bonus > 0) Settle();
            }
        }

        /// <summary>
        /// The daily target: set once the guided shift is over (for the hours left of that day), judged when the day has
        /// closed at every site, and set again for the new day. A target met pays its reward and XP and adds to the streak;
        /// a missed one starts the streak again. Told through the site on screen.
        /// </summary>
        public void CheckDaily()
        {
            var lead = Active.state;
            if (lead.gameOver || lead.tutorial.active) return;
            // a challenge career has no daily target (Config/Challenges)
            if (progress.challenge != null) return;
            var d = progress.daily;
            double hoursLeft = 24 - Format.HourOf(lead.time);
            if (d == null)
            {
                progress.daily = Daily.MakeDailyTarget(States, lead.day, hoursLeft, 0, 0);
                return;
            }
            if (lead.day <= d.day) return;
            var p = Daily.DailyProgress(States, d.day);
            bool met = Daily.DailyMet(d, p);
            var ctx = LeadContext();
            double onTime = p.shipments != 0 ? JsMath.Round(((p.shipments - p.late) / (double)p.shipments) * 100) : 0;
            var kind = Daily.KindOf(d);
            bool profit = kind == DailyKind.profit;
            string Pct(double x) => $"{Js.S(JsMath.Round(x * 100))}%";
            string penaltyPart = p.revenue > 0 ? Pct(p.penalties / p.revenue) : "none";
            int streak = 0;
            // whole days are left of a day that has just begun (a target from a game left for days is not caught up)
            DailyTarget Next(int st) => Daily.MakeDailyTarget(States, lead.day, hoursLeft, st, Math.Max(d.best, st));
            if (met)
            {
                streak = d.streak + 1;
                lead.economy.cash += d.reward;
                Helpers.AddLedger(ctx, LedgerKind.revenue, d.reward, $"Day {d.day} target");
                progress.xp += Daily.DAILY.xp;
                // the board's week counts it (round 8: Config/Board)
                BoardSystem.NoteDaily(progress, d.day);
                string how = profit ? $"{Format.FmtMoney(p.net, true)} net against {Format.FmtMoney(d.net ?? 0)}"
                    : kind == DailyKind.revenue ? $"{Format.FmtMoney(p.revenue)} of revenue against {Format.FmtMoney(d.revenue ?? 0)}"
                    : kind == DailyKind.clean ? $"{p.shipments} of {d.shipments} shipments, penalties {penaltyPart} of revenue"
                    : $"{p.shipments} of {d.shipments} shipments, {Js.S(onTime)}% on time";
                Helpers.Notify(
                    ctx,
                    NotificationSeverity.success,
                    $"Day {d.day} target met",
                    $"{how}: {Format.FmtMoney(d.reward, true)} and +{Js.S(Daily.DAILY.xp)} XP.{(streak > 1 ? $" {streak} days in a row." : "")} Today: {Daily.DAILY_KIND_NAME[Daily.KindOf(Next(streak))].ToLowerInvariant()}.",
                    null,
                    true);
                ctx.fx.Add(new SoundEffect { id = SoundId.cash });
            }
            else
            {
                string why = profit
                    ? $"{Format.FmtMoney(p.net, true)} net of the {Format.FmtMoney(d.net ?? 0)} needed"
                    : kind == DailyKind.revenue
                        ? $"{Format.FmtMoney(p.revenue)} of revenue of the {Format.FmtMoney(d.revenue ?? 0)} needed"
                    : kind == DailyKind.clean && p.shipments >= d.shipments
                        ? $"penalties {penaltyPart} of revenue, {Pct(d.penaltyShare ?? Daily.DAILY.cleanShare)} at most"
                    : p.shipments < d.shipments
                        ? $"{p.shipments} of {d.shipments} shipments"
                        : $"{Js.S(onTime)}% on time, {Js.S(JsMath.Round(d.onTime * 100))}% needed";
                Helpers.Notify(ctx, NotificationSeverity.info, $"Day {d.day} target missed", $"{why}.{(d.streak > 0 ? $" The {d.streak}-day streak starts again." : "")} Today: {Daily.DAILY_KIND_NAME[Daily.KindOf(Next(0))].ToLowerInvariant()}.", null, false);
            }
            progress.daily = Next(streak);
            // into the company total now, so switching site before the next tick cannot drop the reward
            Settle();
        }

        /// <summary>A new network level (raised by whichever site's progression ran first) is told at the site on screen.</summary>
        void AnnounceLevel()
        {
            var next = Levels.LEVELS.FindFirst(l => l.level == progress.level);
            if (next == null) return;
            var ctx = LeadContext();
            Helpers.Notify(ctx, NotificationSeverity.success, $"Network level {next.level}: {next.name}", next.unlockText);
            ctx.fx.Add(new SoundEffect { id = SoundId.success });
        }

        /// <summary>
        /// One low-cash warning a day for the company, once the balance no longer covers the next shift's wages at every
        /// site together (not during the guided shift, not once the game is over).
        /// </summary>
        public void CheckCash()
        {
            var lead = Active.state;
            if (lead.gameOver || lead.tutorial.active) return;
            var states = States;
            double warnedAt = double.NegativeInfinity;
            foreach (var st in states) warnedAt = Math.Max(warnedAt, st.cashWarnedAt);
            if (warnedAt >= 0 && lead.time - warnedAt <= DAY_SIM_SECONDS) return;
            double sum = 0;
            foreach (var st in states) sum += EconomySystem.NextShiftWages(st);
            double need = Math.Ceiling(sum);
            double c = lead.economy.cash;
            if (c >= need) return;
            foreach (var st in states) st.cashWarnedAt = lead.time;
            var ctx = LeadContext();
            string credit = c < 0 ? $" {Format.FmtMoney(Helpers.CreditLeft(lead))} of the {Format.FmtMoney(-Helpers.CreditLimit(lead))} credit line is left." : "";
            Helpers.Notify(
                ctx,
                NotificationSeverity.warning,
                "Cash is running low",
                $"{Format.FmtMoney(c)} in the account against {Format.FmtMoney(need)} for the next shift's wages. Deliver the orders you have and hold off on purchases until it recovers.{credit}",
                null,
                true,
                NotificationLink.performance);
        }

        /// <summary>
        /// The credit line, told as it is used up: a critical notice the first time cash drops below zero and again once
        /// little of the line is left. Once per crossing.
        /// </summary>
        public void CheckCredit()
        {
            var lead = Active.state;
            if (lead.gameOver || lead.tutorial.active) return;
            double limit = Helpers.CreditLimit(lead);
            int band = CreditBand(lead.economy.cash, limit);
            if (band <= creditAlerted)
            {
                // back over a threshold only counts once clear of it, so cash hovering at one is told once
                creditAlerted = Math.Min(creditAlerted, CreditBand(lead.economy.cash, limit, CREDIT_ALERT_MARGIN));
                return;
            }
            creditAlerted = band;
            var ctx = LeadContext();
            string left = Format.FmtMoney(Helpers.CreditLeft(lead));
            string line = Format.FmtMoney(-limit);
            // with the rescue loan on and not yet used, the end of the line is the bank's loan instead
            bool rescue = rescueLoan && progress.loan == null;
            string end = rescue ? "where the rescue loan (Settings) steps in, once a career" : "which ends the career";
            if (band == 1)
                Helpers.Notify(ctx, NotificationSeverity.critical, "Cash is below zero", $"The bank allows {line} of credit{(Business.On(lead) ? " (its overdraft and what it advances on your invoices)" : "")} and freezes the account at {Format.FmtMoney(limit)}, {end}. {left} of credit is left.", null, true, NotificationLink.performance);
            else
                Helpers.Notify(ctx, NotificationSeverity.critical, "Credit line nearly used up", $"{left} of the {line} credit line is left; below {Format.FmtMoney(limit)} the bank {(rescue ? "lends its one rescue loan" : "freezes the account")}. Deliver what you have and cut shifts or crews.", null, true, NotificationLink.performance);
        }

        /// <summary>Pay out any career goal met since the last check (into the company cash, through the site on screen).</summary>
        public void CheckGoals()
        {
            var done = progress.goals ??= new List<string>();
            // the guided first shift has its own steps; goals met during it pay out when it ends
            if (Active.state.tutorial.active) return;
            // a challenge career pays no goals (Config/Challenges)
            if (progress.challenge != null) return;
            // once every goal is done, the career milestones take over; the national stage's chapter pays beside them (round 8)
            if (Goals.AllGoalsDone(progress)) CheckMilestones();
            else PayGoals();
            PayNation();
        }

        /// <summary>Pay any of the first eighteen goals met since the last check.</summary>
        void PayGoals()
        {
            var done = progress.goals;
            var facts = Goals.GoalFactsOf(States, progress);
            var met = Goals.GOALS.Filter(g => !done.Contains(g.id) && Goals.GoalStatus(g, facts).done);
            if (met.Count == 0) return;
            foreach (var g in met) done.Add(g.id);
            // several can land in one check: only the last notice points at what comes next
            var next = Goals.GOALS.FindFirst(x => !done.Contains(x.id));
            var s = Active.state;
            var ctx = SimContext.Make(s, Active.effects, TICK);
            for (int i = 0; i < met.Count; i++)
            {
                var g = met[i];
                s.economy.cash += g.reward;
                Helpers.AddLedger(ctx, LedgerKind.revenue, g.reward, $"Goal: {g.title}");
                string after = i < met.Count - 1 ? "" : next != null ? $" Next: {next.title}." : $" Every goal is done: the {Goals.MILESTONES_CHAPTER.ToLowerInvariant()} on the Goals tab keep going from here.";
                Helpers.Notify(ctx, NotificationSeverity.success, $"Goal complete: {g.title}", $"{Format.FmtMoney(g.reward, true)} to the company.{after}", null, true, NotificationLink.goals);
            }
            ctx.fx.Add(new SoundEffect { id = SoundId.success });
            // into the company total now, so switching site and acting there before the next tick cannot drop it
            Settle();
        }

        /// <summary>
        /// The career milestones (Goals.LADDERS), once every goal is done: each ladder's next rung pays out when it is met,
        /// one rung a ladder a check, told like a goal with the rung that comes after it.
        /// </summary>
        void CheckMilestones()
        {
            var facts = Goals.GoalFactsOf(States, progress);
            var s = Active.state;
            SimContext ctx = null;
            foreach (var l in Goals.LADDERS)
            {
                int n = Goals.NextRung(progress, l);
                double? target = l.target(n);
                if (target == null || l.value(facts) < target.Value) continue;
                progress.goals.Add(Goals.RungId(l, n));
                double reward = l.reward(n, target.Value);
                ctx ??= SimContext.Make(s, Active.effects, TICK);
                s.economy.cash += reward;
                Helpers.AddLedger(ctx, LedgerKind.revenue, reward, $"Milestone: {l.title(target.Value)}");
                double? after = l.target(n + 1);
                string next = after != null ? $" Next: {l.title(after.Value)}." : " That ladder is complete.";
                Helpers.Notify(ctx, NotificationSeverity.success, $"Milestone: {l.title(target.Value)}", $"{Format.FmtMoney(reward, true)} to the company.{next}", null, true, NotificationLink.goals);
            }
            if (ctx == null) return;
            ctx.fx.Add(new SoundEffect { id = SoundId.success });
            Settle();
        }

        /// <summary>Effects for the UI: everything from the site on screen, alerts from the rest.</summary>
        public List<SimEffect> DrainEffects()
        {
            var o = Active.DrainEffects();
            foreach (var kv in sites)
            {
                string id = kv.Key;
                var sim = kv.Value;
                if (id == activeId) continue;
                string shortName = Sites.SiteDef(id).@short;
                var fx = sim.DrainEffects();
                foreach (var e in fx)
                {
                    if (!(e is ToastEffect te)) continue;
                    // contract news is never held back: clients do not wait
                    if (te.link == NotificationLink.contracts)
                    {
                        o.Add(new ToastEffect { severity = te.severity, title = $"{shortName}: {te.title}", body = te.body, entity = te.entity, link = te.link, siteId = id });
                        o.Add(new SoundEffect { id = te.severity == NotificationSeverity.warning || te.severity == NotificationSeverity.critical ? SoundId.warning : SoundId.chime });
                        continue;
                    }
                    if (te.severity != NotificationSeverity.critical && te.severity != NotificationSeverity.warning) continue;
                    double t = sim.state.time;
                    if (te.severity == NotificationSeverity.warning && t - (lastAlert.TryGetValue(id, out var la) ? la : double.NegativeInfinity) < ALERT_GAP) continue;
                    lastAlert[id] = t;
                    o.Add(new ToastEffect { severity = te.severity, title = $"{shortName}: {te.title}", body = te.body, entity = te.entity, link = te.link, siteId = id });
                    o.Add(new SoundEffect { id = SoundId.warning });
                }
                // a new decision there: one notice, with the way to it (the card shows once the site is on screen)
                seenDecisions.TryGetValue(id, out var seen);
                var open = sim.state.events.Filter(e => !e.resolved);
                foreach (var ev in open)
                {
                    if (seen != null && seen.Contains(ev.id)) continue;
                    string def = ev.options.FindFirst(op => op.id == ev.defaultOption)?.label ?? ev.defaultOption;
                    o.Add(new ToastEffect
                    {
                        severity = NotificationSeverity.warning,
                        title = $"{shortName}: Decision needed: {ev.title}",
                        // in real seconds at this speed, as the card will count them
                        body = $"Its {Js.S(RealSecondsLeft(JsMath.Round(ev.expiresAt - sim.state.time), speed))} s timer waits until you are there; {def} if it runs out.",
                        entity = null,
                        siteId = id,
                    });
                    o.Add(new SoundEffect { id = SoundId.warning });
                }
                var ids = new HashSet<string>();
                foreach (var e in open) ids.Add(e.id);
                seenDecisions[id] = ids;
            }
            return o;
        }

        /// <summary>Can this site be opened now? Returns the reason it cannot, or null.</summary>
        public string OpenBlocker(string id)
        {
            var def = Sites.SiteDef(id);
            if (sites.ContainsKey(id)) return $"{def.name} is already open.";
            var lead = Active.state;
            return Blockers.LevelBlocker(progress.level, def.unlockLevel) ?? Blockers.ReputationBlocker(lead.reputation, def.minReputation) ?? Blockers.CashBlocker(lead.economy.cash, def.openCost, def.name);
        }

        /// <summary>Lease, fit out and staff a new site; it starts running straight away.</summary>
        public NetworkResult OpenSite(string id)
        {
            string why = OpenBlocker(id);
            if (why != null) return new NetworkResult { ok = false, message = why };
            var lead = Active.state;
            int index = Sites.SITES.FindIndexOf(s => s.id == id);
            var state = InitialState.CreateSiteState(id, new SiteOpening
            {
                seed = (int)(((long)lead.seed * 7919 + (long)index * 104729) % 2147483647),
                time = lead.time,
                tick = lead.tick,
                day = lead.day,
                cash = lead.economy.cash,
                reputation = lead.reputation,
                progress = progress,
                settings = new SimSettings { autopilot = true, taskPolicy = lead.settings.taskPolicy, chargeThreshold = lead.settings.chargeThreshold, forkliftsPerDoor = lead.settings.forkliftsPerDoor },
            });
            sites[id] = new Simulation(state);
            Spread(state);
            return new NetworkResult { ok = true, message = $"{Sites.SiteDef(id).name} is open." };
        }

        public bool SwitchTo(string id)
        {
            if (!sites.ContainsKey(id) || id == activeId) return false;
            // leave the old site's pending effects behind (its sounds should not play here); a card the player was looking
            // at there is not news once the site is in the background
            Active.DrainEffects();
            var ids = new HashSet<string>();
            foreach (var e in Active.state.events) if (!e.resolved) ids.Add(e.id);
            seenDecisions[activeId] = ids;
            activeId = id;
            Active.DrainEffects();
            return true;
        }
    }
}
