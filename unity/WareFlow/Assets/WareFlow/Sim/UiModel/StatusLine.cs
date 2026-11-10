namespace WareFlow.Sim.UiModel
{
    /// <summary>
    /// The line of counts under the tabs: the trucks on site, the forklifts at work out of the fleet and the shipments
    /// done. A forklift broken down or in for its service is not at work (the busy share in MetricsSystem leaves it out
    /// too): it is counted apart as down, and only while there is one.
    /// </summary>
    public static class StatusLine
    {
        /// <summary>Broken down, or standing in for its service (a forklift in service is broken with Maintenance.InService).</summary>
        public static bool Down(Forklift f) => f.status == ForkliftStatus.broken;

        /// <summary>Doing something: not idle, not on a charger and not down.</summary>
        public static bool Busy(Forklift f) => f.status != ForkliftStatus.idle && f.status != ForkliftStatus.charging && !Down(f);

        /// <summary>
        /// "3 trucks on site · 2/4 forklifts busy · 1 down · 18 shipments done", and the game over once the credit line is
        /// used up; one truck or one shipment in the singular ("1 truck on site", "1 shipment done").
        /// </summary>
        public static string Text(GameState s, bool gameOver)
        {
            int onSite = s.trucks.CountWhere(Helpers.IsOnSite);
            int busy = s.forklifts.CountWhere(Busy);
            int down = s.forklifts.CountWhere(Down);
            string downText = down > 0 ? $" · {down} down" : "";
            string over = gameOver ? " · GAME OVER: the credit line is used up" : "";
            return $"{Format.Plural(onSite, "truck")} on site · {busy}/{s.forklifts.Count} forklifts busy{downText} · {Format.Plural(s.progress.shipmentsCompleted, "shipment")} done{over}";
        }
    }
}
