using System;
using WareFlow.Sim.Config;

namespace WareFlow.Sim.UiModel
{
    /// <summary>
    /// One place for the reason something cannot be bought or opened yet, so the site menu, the Upgrades tab and the
    /// Goals card all say it the same way. Each helper returns one short sentence, or null once the condition is met.
    /// </summary>
    public static class Blockers
    {
        /// <summary>"Opens at network level 2." while the network is below the level required.</summary>
        public static string LevelBlocker(int level, int required) => level < required ? $"Opens at network level {required}." : null;

        /// <summary>"Needs 65 reputation (you have 61)." while the company's reputation is below what is required.</summary>
        public static string ReputationBlocker(double reputation, double required) =>
            reputation < required ? $"Needs {Format.FmtInt(required)} reputation (you have {Math.Floor(reputation)})." : null;

        /// <summary>"Riverside Hub costs $30,000; $12,400 more needed." while the company cash is short of the cost.</summary>
        public static string CashBlocker(double cash, double cost, string what) =>
            cash >= cost ? null : $"{what} costs {Format.FmtMoney(cost)}; {Format.FmtMoney(cost - cash)} more needed.";

        /// <summary>
        /// "That would pass the $15,000 credit line; $320 of credit is left." while a spend would end the run
        /// (helpers.creditLeft); `limit` is where the bank freezes the account (lower in a career that keeps the real books).
        /// </summary>
        public static string CreditBlocker(double creditLeft, double cost, double limit = Balance.CREDIT_LIMIT) =>
            creditLeft >= cost ? null : $"That would pass the {Format.FmtMoney(-limit)} credit line; {Format.FmtMoney(Math.Max(0, creditLeft))} of credit is left.";

        /// <summary>The same for a site's company now: its credit left and the bank's limit (Helpers.CreditLimit).</summary>
        public static string CreditBlocker(GameState s, double cost) => CreditBlocker(Helpers.CreditLeft(s), cost, Helpers.CreditLimit(s));
    }
}
