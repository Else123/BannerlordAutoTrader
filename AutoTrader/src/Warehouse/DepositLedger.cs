using System.Collections.Generic;

namespace AutoTrader.Warehouse
{
    /// <summary>
    /// What one trade run moved into the warehouse, so that a Reset or Cancel of the trade screen can take
    /// exactly that back out. Engine-free so it can be unit tested without a running game.
    ///
    /// Why the run's deposits are undone on Reset instead of being deferred until Done: the deposit leaves the
    /// party at once, so the screen, the cargo weight and the run's report all show the true state, and nothing
    /// is pending when the screen closes in a way that skips the Done path. The price is that Reset (which
    /// restores the party from the screen's opening snapshot) must be answered by taking the goods back out of
    /// the stash. <see cref="TakeAll"/> hands every entry out once and empties the ledger, so a second Reset,
    /// or a later screen, finds nothing left to undo and cannot undo it twice.
    /// </summary>
    public sealed class DepositLedger<T>
    {
        private readonly List<KeyValuePair<T, int>> _entries = new List<KeyValuePair<T, int>>();

        /// <summary>Units deposited and not yet undone.</summary>
        public int Units { get; private set; }

        /// <summary>Notes a deposit; an amount of 0 or less is ignored.</summary>
        public void Record(T deposit, int amount)
        {
            if (amount <= 0)
            {
                return;
            }
            _entries.Add(new KeyValuePair<T, int>(deposit, amount));
            Units += amount;
        }

        /// <summary>Returns every recorded deposit and empties the ledger: an undo happens once.</summary>
        public IReadOnlyList<KeyValuePair<T, int>> TakeAll()
        {
            List<KeyValuePair<T, int>> taken = new List<KeyValuePair<T, int>>(_entries);
            Clear();
            return taken;
        }

        /// <summary>Forgets the deposits without undoing them (a new run, or deposits that stay).</summary>
        public void Clear()
        {
            _entries.Clear();
            Units = 0;
        }
    }
}
