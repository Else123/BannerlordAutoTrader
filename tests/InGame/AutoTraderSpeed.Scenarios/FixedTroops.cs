using System;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.ObjectSystem;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// Gives the main party a fixed number of plain foot troops for the length of a scenario, so the
    /// figures the mod reads (members, cargo capacity, herd room) do not depend on how big the rig's
    /// savegame party happens to be (a lone hero: capacity 30, one member). <see cref="Remove"/> takes
    /// them out again without game ticks, so a scenario can call it from its finally block.
    ///
    /// What the troops change, all of it live (no tick runs while the rig holds the campaign time):
    /// the member count (<c>PartyBase.NumberOfAllMembers</c>), the cargo capacity (10 + 20 per healthy
    /// member, <c>DefaultInventoryCapacityModel</c>), the foot troop count the mount logic reads
    /// (<c>NumberOfMenWithoutHorse</c>) and the food days (consumption is members / 20 per day, so a
    /// large party has about no food days left). Not changed until a day passes: wages, morale (the
    /// party size limit only enters <c>DefaultPartyMoraleModel</c> as a daily effect) and the food stock.
    /// The only listeners of the roster change are quest logs (<c>OnPartySizeChanged</c> of the story
    /// "create kingdom" quest and the lord garrison issue quest), which only matter while such a quest is
    /// active.
    /// </summary>
    internal sealed class FixedTroops
    {
        /// <summary>Enough for a cargo capacity in the hundreds and a herd room of dozens.</summary>
        public const int DefaultCount = 50;

        private readonly TroopRoster _roster;
        private readonly CharacterObject _troop;
        private readonly int _added;

        private FixedTroops(TroopRoster roster, CharacterObject troop, int added)
        {
            _roster = roster;
            _troop = troop;
            _added = added;
        }

        /// <summary>The troop type added, for the scenario log.</summary>
        public string TroopId => _troop.StringId;

        /// <summary>How many troops this fixture added (all healthy).</summary>
        public int Added => _added;

        /// <summary>
        /// Adds <paramref name="count"/> healthy troops of the player's basic culture troop (a recruit
        /// without a horse). Throws <see cref="InvalidOperationException"/> when no suitable troop type exists,
        /// which ends the scenario as a setup error.
        /// </summary>
        public static FixedTroops Add(int count)
        {
            CharacterObject troop = PickTroop();
            if (troop == null)
            {
                throw new InvalidOperationException("no regular, unmounted troop type for the party");
            }

            TroopRoster roster = MobileParty.MainParty.MemberRoster;
            int before = roster.GetTroopCount(troop);
            roster.AddToCounts(troop, count);
            return new FixedTroops(roster, troop, roster.GetTroopCount(troop) - before);
        }

        /// <summary>
        /// Like <see cref="Add"/>, but with unmounted regular troops of tier 2 to 3 (a realistic early-game wage bill
        /// instead of the recruits' minimum). Walks the upgrade tree of the player's basic culture troop and takes
        /// the first unmounted tier 3 troop by string id, else tier 2; falls back to any unmounted tier 2-3 soldier
        /// of the player's culture. Throws <see cref="InvalidOperationException"/> when none exists.
        /// </summary>
        public static FixedTroops AddMidTier(int count)
        {
            CharacterObject troop = PickMidTierTroop();
            if (troop == null)
            {
                throw new InvalidOperationException("no unmounted tier 2-3 troop type for the party");
            }

            TroopRoster roster = MobileParty.MainParty.MemberRoster;
            int before = roster.GetTroopCount(troop);
            roster.AddToCounts(troop, count);
            return new FixedTroops(roster, troop, roster.GetTroopCount(troop) - before);
        }

        private static CharacterObject PickMidTierTroop()
        {
            CharacterObject root = Hero.MainHero.Culture?.BasicTroop ?? Clan.PlayerClan?.Culture?.BasicTroop;
            var tree = new System.Collections.Generic.List<CharacterObject>();
            var queue = new System.Collections.Generic.Queue<CharacterObject>();
            if (root != null)
            {
                queue.Enqueue(root);
            }
            while (queue.Count > 0 && tree.Count < 200)
            {
                CharacterObject node = queue.Dequeue();
                if (tree.Contains(node))
                {
                    continue;
                }
                tree.Add(node);
                if (node.UpgradeTargets != null)
                {
                    foreach (CharacterObject next in node.UpgradeTargets)
                    {
                        queue.Enqueue(next);
                    }
                }
            }

            foreach (int tier in new[] { 3, 2 })
            {
                CharacterObject found = tree
                    .Where(c => c != null && !c.IsHero && !c.IsMounted && c.Tier == tier)
                    .OrderBy(c => c.StringId, StringComparer.Ordinal).FirstOrDefault();
                if (found != null)
                {
                    return found;
                }
            }

            return MBObjectManager.Instance.GetObjectTypeList<CharacterObject>()
                .Where(c => !c.IsHero && !c.IsMounted && c.IsSoldier && c.Culture == Hero.MainHero.Culture && c.Tier >= 2 && c.Tier <= 3)
                .OrderBy(c => c.StringId, StringComparer.Ordinal).FirstOrDefault();
        }

        /// <summary>
        /// Takes the added troops out again and returns a line for the scenario log. Never throws: a cleanup
        /// error must not hide the scenario's own outcome, so it is reported in the returned line instead.
        /// </summary>
        public string Remove()
        {
            try
            {
                int present = _roster.GetTroopCount(_troop);
                int remove = Math.Min(present, _added);
                if (remove > 0)
                {
                    _roster.AddToCounts(_troop, -remove);
                }

                return "removed " + remove + " x " + _troop.StringId + " from the party"
                    + (remove == _added ? string.Empty : " (added " + _added + ", " + (_added - remove) + " were gone already)");
            }
            catch (Exception e)
            {
                return "removing the added troops failed: " + e.GetType().Name + ": " + e.Message;
            }
        }

        // The culture's recruit is in every culture file the game ships; the looter is a fallback that
        // exists in the base game's bandit file. Heroes and mounted troops would change the foot troop count.
        private static CharacterObject PickTroop()
        {
            CharacterObject[] candidates =
            {
                Hero.MainHero.Culture?.BasicTroop,
                Clan.PlayerClan?.Culture?.BasicTroop,
                MBObjectManager.Instance.GetObject<CharacterObject>("looter")
            };

            foreach (CharacterObject candidate in candidates)
            {
                if (candidate != null && !candidate.IsHero && !candidate.IsMounted)
                {
                    return candidate;
                }
            }

            return null;
        }
    }
}
