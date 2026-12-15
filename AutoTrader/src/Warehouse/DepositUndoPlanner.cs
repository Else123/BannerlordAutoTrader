namespace AutoTrader.Warehouse
{
    /// <summary>What to do with one recorded warehouse deposit when the trade screen is reset.</summary>
    public struct UndoStep
    {
        /// <summary>Units to take back out of the stash.</summary>
        public int Return;
        /// <summary>Units that stay stored on purpose (the screen's snapshot no longer holds them in the party).</summary>
        public int Kept;
        /// <summary>Units that should have gone back but cannot (element missing from the stash, or fewer there than recorded).</summary>
        public int Shortfall;
    }

    /// <summary>
    /// Decides, without the game, how much of one deposit a Reset takes back out of the stash. Engine-free so it
    /// can be unit tested; the connector applies the answer and reports shortfalls to the player.
    /// </summary>
    public static class DepositUndoPlanner
    {
        /// <summary>Marks "the stash has no such element" for <paramref name="unitsInStash"/>.</summary>
        public const int Missing = -1;

        /// <param name="snapshotUnchanged">
        /// True while the screen's opening snapshot of the party is still the one Reset restores from (so the
        /// stored goods come back to the party). False after the screen took a new snapshot (slaughtering or
        /// donating): that one lacks the stored goods, Reset does not return them, and they must stay stored.
        /// </param>
        /// <param name="recorded">Units the run deposited.</param>
        /// <param name="unitsInStash">Units of that element in the stash now, or <see cref="Missing"/>.</param>
        public static UndoStep Plan(bool snapshotUnchanged, int recorded, int unitsInStash)
        {
            if (recorded <= 0)
            {
                return new UndoStep();
            }
            if (!snapshotUnchanged)
            {
                return new UndoStep { Kept = recorded };
            }
            int available = unitsInStash < 0 ? 0 : unitsInStash;
            int back = recorded < available ? recorded : available;
            return new UndoStep { Return = back, Shortfall = recorded - back };
        }
    }
}
