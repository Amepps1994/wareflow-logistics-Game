namespace WareFlow.Sim.UiModel
{
    /// <summary>
    /// A two-step order (the Contracts page's Cancel… then Cancel · fee, in one button): the first press arms it and the
    /// button or row asks again, a second press of the same thing runs it. It lapses LAPSE_SECONDS after the first press,
    /// and a press sooner than MIN_SECONDS after it is the second click of a double-click (or Enter pressed twice at once),
    /// which neither runs it nor lets it go. Times are the caller's real-time clock in seconds, so it runs out while the
    /// game is paused too. Held by the HUD and drawn from (the panel is built again every 0.4 s); nothing of it is saved.
    /// </summary>
    public sealed class ConfirmGate
    {
        /// <summary>How long an armed order waits for its second press.</summary>
        public const double LAPSE_SECONDS = 4;
        /// <summary>
        /// A second press sooner than this after the first is a double-click's, not a decision: the HUD's double-click time
        /// (Windows' default, as HudPages4.DOUBLE_CLICK, FloorOnce and WorldClick have it).
        /// </summary>
        public const double MIN_SECONDS = 0.5;

        string key;
        double armedAt;

        /// <summary>What waits for its second press (null when nothing does).</summary>
        public string Key => key;

        /// <summary>`k` waits for its second press now.</summary>
        public bool Armed(string k, double now) => k != null && key == k && now - armedAt < LAPSE_SECONDS;

        /// <summary>Something was armed and its time is up.</summary>
        public bool Lapsed(double now) => key != null && now - armedAt >= LAPSE_SECONDS;

        /// <summary>
        /// A press of `k`: true when the order should run now (nothing to confirm, or this is its second press, after which
        /// the gate is clear); false when this press armed it (the first, the first since another was armed or since it
        /// lapsed) or came within MIN_SECONDS of arming it (it stays armed).
        /// </summary>
        public bool Press(string k, double now)
        {
            if (k == null) return true;
            if (Armed(k, now))
            {
                if (now - armedAt < MIN_SECONDS) return false;
                Clear();
                return true;
            }
            key = k;
            armedAt = now;
            return false;
        }

        /// <summary>Nothing waits any more (another selection, Escape, the menu closed).</summary>
        public void Clear()
        {
            key = null;
            armedAt = 0;
        }
    }
}
