using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace AutoTraderSpeed.Scenarios
{
    /// <summary>
    /// autotrader.speed-model: the vanilla speed-model rules the mount logic relies on (the header of
    /// PartySpeedAdvisor; docs/SPEC-MOUNT-LOGIC-DOCS.md AC8), measured on the live main party.
    /// With "foot" = foot soldiers and "men" = all members:
    ///  1. herd &lt;= men: speed with foot + 20 spare riding mounts equals speed with foot spare mounts
    ///     (the 20 extra mounts join the herd, which costs nothing while herd &lt;= men);
    ///  2. herd &gt; men: with men - 10 pack animals, foot + 20 mounts make the herd men + 10, and the speed is
    ///     lower than with foot mounts (herd men - 10);
    ///  3. speed with foot spare mounts is higher than with foot - 10 (the mounted-footmen bonus,
    ///     0.15 * mounted / men).
    ///
    /// Speed is read from <c>Campaign.Current.Models.PartySpeedCalculatingModel.CalculateBaseSpeed(party)</c>:
    /// it is the model term that holds the herd and mounted-footmen factors, is computed live from the
    /// rosters (no tick needed), and does not write the party's cached speed the way
    /// <c>MobileParty.SpeedExplained</c> does; <c>CalculateFinalSpeed</c> only adds terrain, night and
    /// map-event terms, which are the same for every measurement here.
    ///
    /// Deterministic setup: <see cref="FixedTroops"/> adds 50 plain recruits and the party's item roster is
    /// emptied, so no spare mounts, pack animals or livestock of the savegame remain and the cargo weight is 0
    /// (animals weigh 0 on land; with weight 0 the cargo factor is skipped, so the capacity the added animals
    /// bring cannot move the speed). Every measurement sets the roster to exactly the mounts and pack animals
    /// it needs (plain items without modifier: vanilla only counts unmodified mounts). The finally block
    /// restores the item roster through <see cref="TradeStateBackup"/> and removes the troops; the campaign is
    /// never saved.
    /// </summary>
    public sealed class SpeedModelScenario : IScenario
    {
        private const int ExtraMounts = 20;
        private const int FewerMounts = 10;

        // Equal speeds come from the same arithmetic on the same inputs; different ones differ by percents.
        private const float EqualTolerance = 0.0001f;
        private const float MinDifference = 0.001f;

        public string Id => "autotrader.speed-model";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            MobileParty party = MobileParty.MainParty;
            PartySpeedModel model = Campaign.Current.Models.PartySpeedCalculatingModel;
            ctx.Check("setup.model", model != null, "PartySpeedCalculatingModel present", model != null ? model.GetType().FullName : "null");

            // The herd and mounted-footmen rules are land rules; at sea the naval model computes another speed.
            bool onLand = !party.IsCurrentlyAtSea;
            ctx.Check("setup.on-land", onLand, "main party on land", onLand ? "land" : "at sea");

            // Attached parties add their own men and animals to the main party's figures.
            int attached = party.AttachedParties.Count;
            ctx.Check("setup.no-attached-parties", attached == 0, "no attached parties", attached.ToString());

            ItemObject mount = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.HasHorseComponent && i.HorseComponent.IsMount && !i.HorseComponent.IsPackAnimal
                    && !i.HorseComponent.IsLiveStock && i.ItemCategory == DefaultItemCategories.Horse && !i.NotMerchandise)
                .OrderBy(i => i.Value)
                .FirstOrDefault();
            ctx.Check("setup.mount", mount != null, "a plain regular riding mount exists", mount != null ? mount.StringId : "none");

            ItemObject pack = MBObjectManager.Instance.GetObjectTypeList<ItemObject>()
                .Where(i => i.HasHorseComponent && i.HorseComponent.IsPackAnimal && !i.NotMerchandise)
                .OrderBy(i => i.Value)
                .FirstOrDefault();
            ctx.Check("setup.pack-animal", pack != null, "a pack animal exists", pack != null ? pack.StringId : "none");

            // TradeStateBackup needs a town; nothing of it is changed here, only the party roster is.
            Settlement town = TownFixture.FindTown(null);
            ctx.Check("setup.town", town != null, "a town for the backup", town != null ? town.StringId : "none");
            if (model == null || !onLand || attached != 0 || mount == null || pack == null || town == null)
            {
                yield break;
            }

            TradeStateBackup backup = TradeStateBackup.Capture(town);
            FixedTroops troops = null;
            try
            {
                troops = FixedTroops.Add(FixedTroops.DefaultCount);
                party.ItemRoster.Clear();

                int men = party.MemberRoster.TotalManCount;
                int foot = party.Party.NumberOfMenWithoutHorse;
                float weight = party.TotalWeightCarried;
                ctx.Log("added " + troops.Added + " x " + troops.TroopId + "; men " + men + ", foot " + foot
                    + ", with horse " + party.Party.NumberOfMenWithHorse + ", wounded " + party.MemberRoster.TotalWounded
                    + ", party size limit " + party.Party.PartySizeLimit + ", weight " + weight
                    + "; mount " + mount.StringId + ", pack animal " + pack.StringId + ", model " + model.GetType().Name);

                ctx.Check("setup.no-cargo", weight == 0f, "cargo weight 0 after emptying the roster", weight.ToString());
                bool roomForCases = foot >= FewerMounts && ExtraMounts <= men;
                ctx.Check("setup.party-size", roomForCases,
                    "foot >= " + FewerMounts + " and " + ExtraMounts + " <= men", "foot " + foot + ", men " + men);
                if (weight != 0f || !roomForCases)
                {
                    yield break;
                }

                // 1. No pack animals: herd = max(0, mounts - foot) = 0 resp. 20, both <= men.
                float atFoot = Measure(ctx, party, model, mount, foot, pack, 0, foot, men);
                float aboveFoot = Measure(ctx, party, model, mount, foot + ExtraMounts, pack, 0, foot, men);
                ctx.Check("ac8.herd-within-men-equal", Math.Abs(aboveFoot - atFoot) <= EqualTolerance,
                    "speed(foot + " + ExtraMounts + ") == speed(foot) = " + atFoot, aboveFoot.ToString("R"));

                // 2. men - 10 pack animals: herd = men - 10 (foot mounts) resp. men + 10 (foot + 20 mounts).
                int packCount = men - ExtraMounts / 2;
                float packAtFoot = Measure(ctx, party, model, mount, foot, pack, packCount, foot, men);
                float packAboveFoot = Measure(ctx, party, model, mount, foot + ExtraMounts, pack, packCount, foot, men);
                ctx.Check("ac8.herd-above-men-lower", packAboveFoot < packAtFoot - MinDifference,
                    "speed(foot + " + ExtraMounts + ", herd " + (packCount + ExtraMounts) + ") < speed(foot, herd " + packCount + ") = " + packAtFoot,
                    packAboveFoot.ToString("R"));

                // 3. No pack animals: foot mounts carry foot men, foot - 10 mounts leave 10 men walking.
                float belowFoot = Measure(ctx, party, model, mount, foot - FewerMounts, pack, 0, foot, men);
                ctx.Check("ac8.mounted-footmen-faster", atFoot > belowFoot + MinDifference,
                    "speed(foot) = " + atFoot + " > speed(foot - " + FewerMounts + ")", belowFoot.ToString("R"));
            }
            finally
            {
                // The roster first (the troops do not depend on it), so a failing troop removal cannot skip it.
                backup.RestoreAndCheck(ctx);
                if (troops != null)
                {
                    ctx.Log(troops.Remove());
                }
            }
        }

        /// <summary>
        /// Sets the party roster to exactly <paramref name="mounts"/> riding mounts and <paramref name="packs"/> pack
        /// animals, logs the herd the model will see and returns the base speed.
        /// </summary>
        private static float Measure(IScenarioContext ctx, MobileParty party, PartySpeedModel model,
            ItemObject mount, int mounts, ItemObject pack, int packs, int foot, int men)
        {
            ItemRoster roster = party.ItemRoster;
            roster.Clear();
            if (mounts > 0)
            {
                roster.AddToCounts(mount, mounts);
            }

            if (packs > 0)
            {
                roster.AddToCounts(pack, packs);
            }

            if (roster.NumberOfMounts != mounts || roster.NumberOfPackAnimals != packs || roster.NumberOfLivestockAnimals != 0)
            {
                throw new InvalidOperationException("roster not as set: mounts " + roster.NumberOfMounts + "/" + mounts
                    + ", pack " + roster.NumberOfPackAnimals + "/" + packs + ", livestock " + roster.NumberOfLivestockAnimals);
            }

            // Vanilla's herd: pack + livestock + spare mounts beyond the foot soldiers.
            int herd = packs + Math.Max(0, mounts - foot);
            ExplainedNumber speed = model.CalculateBaseSpeed(party, true);
            ctx.Log("mounts " + mounts + ", pack " + packs + ": mounted footmen " + Math.Min(foot, mounts) + ", herd " + herd
                + (herd <= men ? " <= " : " > ") + "men " + men + " -> base speed " + speed.ResultNumber.ToString("R")
                + " [" + speed.GetExplanations().Replace("\r", string.Empty).Replace('\n', '|') + "]");
            return speed.ResultNumber;
        }
    }
}
