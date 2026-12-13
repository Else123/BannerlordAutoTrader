using System.Linq;
using AutoTrader.Trading;
using Xunit;

namespace SpeedTradingTests
{
    public class QuestDemandsTests
    {
        private static QuestDemands Of(params QuestDemand[] demands)
        {
            return new QuestDemands(demands);
        }

        private static QuestDemand ItemDemand(string id, string title = "Quest")
        {
            return new QuestDemand(QuestDemandKind.Item, id, title);
        }

        private static bool Matches(QuestDemands d, string itemId, bool isLivestock, string weaponClass,
            out string title)
        {
            return d.TryMatch(itemId, isLivestock, weaponClass, out title);
        }

        // --- TryMatch ---------------------------------------------------------

        [Fact]
        public void TryMatch_ItemDemand_MatchesSameId()
        {
            var d = Of(ItemDemand("grain", "Bring grain"));

            string title;
            Assert.True(Matches(d, "grain", false, null, out title));
            Assert.Equal("Bring grain", title);
        }

        [Fact]
        public void TryMatch_ItemDemand_IgnoresOtherId()
        {
            var d = Of(ItemDemand("grain", "Bring grain"));

            string title;
            Assert.False(Matches(d, "wine", false, null, out title));
            Assert.Null(title);
        }

        [Fact]
        public void TryMatch_ItemDemand_NullItemIdMatchesNothing()
        {
            var d = Of(ItemDemand("grain"), new QuestDemand(QuestDemandKind.WeaponClass, "OneHandedSword", "Q"));

            string title;
            Assert.False(Matches(d, null, false, null, out title));
        }

        [Fact]
        public void TryMatch_AnyLivestock_MatchesLivestockOnly()
        {
            var d = Of(new QuestDemand(QuestDemandKind.AnyLivestock, null, "Deliver a herd"));

            string title;
            Assert.True(Matches(d, "sheep", true, null, out title));
            Assert.Equal("Deliver a herd", title);
            Assert.False(Matches(d, "grain", false, null, out title));
        }

        [Fact]
        public void TryMatch_WeaponClass_MatchesClass()
        {
            var d = Of(new QuestDemand(QuestDemandKind.WeaponClass, "OneHandedSword", "Arm the gang"));

            string title;
            Assert.True(Matches(d, "sword_1", false, "OneHandedSword", out title));
            Assert.Equal("Arm the gang", title);
            Assert.False(Matches(d, "axe_1", false, "TwoHandedAxe", out title));
        }

        [Fact]
        public void TryMatch_WeaponClass_NullWeaponClassMatchesNothing()
        {
            var d = Of(new QuestDemand(QuestDemandKind.WeaponClass, "OneHandedSword", "Arm the gang"));

            string title;
            Assert.False(Matches(d, "grain", false, null, out title));
        }

        [Fact]
        public void None_MatchesNothing()
        {
            string title;
            Assert.False(Matches(QuestDemands.None, "grain", true, "OneHandedSword", out title));
            Assert.Null(title);
        }

        // --- Implicit (quests that hard-code their goods) ----------------------

        [Fact]
        public void Implicit_HeadmanNeedsGrain_DemandsGrain()
        {
            var d = new QuestDemands(QuestDemands.Implicit("HeadmanNeedsGrainIssueQuest", "Grain for the village"));

            string title;
            Assert.True(Matches(d, "grain", false, null, out title));
            Assert.Equal("Grain for the village", title);
            Assert.False(Matches(d, "wine", false, null, out title));
            Assert.False(Matches(d, "sheep", true, null, out title));
        }

        [Fact]
        public void Implicit_ArmyNeedsSupplies_DemandsGrainWineLivestock()
        {
            var d = new QuestDemands(QuestDemands.Implicit("ArmyNeedsSuppliesIssueQuest", "Army supplies"));

            string title;
            Assert.True(Matches(d, "grain", false, null, out title));
            Assert.Equal("Army supplies", title);
            Assert.True(Matches(d, "wine", false, null, out title));
            Assert.True(Matches(d, "sheep", true, null, out title));
            Assert.False(Matches(d, "iron", false, null, out title));
        }

        [Fact]
        public void Implicit_UnknownType_Empty()
        {
            Assert.Empty(QuestDemands.Implicit("SomeOtherIssueQuest", "Other"));
        }

        [Fact]
        public void Implicit_NullTitle_StillMatches()
        {
            var d = new QuestDemands(QuestDemands.Implicit("HeadmanNeedsGrainIssueQuest", null));

            string title;
            Assert.True(Matches(d, "grain", false, null, out title));
        }

        // --- Describe ------------------------------------------------------------

        [Fact]
        public void Describe_NamesLivestockAndWeaponClassDemands()
        {
            var d = Of(new QuestDemand(QuestDemandKind.AnyLivestock, null, "Deliver a herd"),
                new QuestDemand(QuestDemandKind.WeaponClass, "OneHandedSword", "Arm the gang"));

            string text = d.Describe();

            Assert.Contains("Deliver a herd", text);
            Assert.Contains("any livestock", text);
            Assert.Contains("Arm the gang", text);
            Assert.Contains("OneHandedSword", text);
        }

        [Fact]
        public void Describe_ListsQuestTitles()
        {
            var d = Of(ItemDemand("grain", "Bring grain"), ItemDemand("wine", "Bring wine"));

            string text = d.Describe();

            Assert.Contains("Bring grain", text);
            Assert.Contains("Bring wine", text);
        }

        // --- Collect (one broken quest must not blind the filter to the others) ---

        [Fact]
        public void Collect_ReaderThrows_OtherQuestsStillHonoured()
        {
            var quests = new[] { "good1", "bad", "good2" };

            var d = QuestDemands.Collect(quests,
                q =>
                {
                    if (q == "bad") throw new System.InvalidOperationException("boom");
                    return new[] { ItemDemand(q, "Title " + q) };
                },
                null);

            string title;
            Assert.True(Matches(d, "good1", false, null, out title));
            Assert.True(Matches(d, "good2", false, null, out title));
            Assert.False(Matches(d, "bad", false, null, out title));
        }

        [Fact]
        public void Collect_ReaderThrows_ReportsTheError()
        {
            var quests = new[] { "good", "bad" };
            string failedQuest = null;
            System.Exception failure = null;

            QuestDemands.Collect(quests,
                q => Lazy(q),
                (q, e) => { failedQuest = q; failure = e; });

            Assert.Equal("bad", failedQuest);
            Assert.IsType<System.InvalidOperationException>(failure);
        }

        [Fact]
        public void Collect_NullQuests_ReturnsNone()
        {
            var d = QuestDemands.Collect<string>(null, q => new[] { ItemDemand(q) }, null);

            Assert.Same(QuestDemands.None, d);
        }

        [Fact]
        public void Collect_ReaderReturnsNull_IsIgnored()
        {
            var d = QuestDemands.Collect(new[] { "a", "b" },
                q => q == "a" ? null : new[] { ItemDemand(q) },
                null);

            string title;
            Assert.True(Matches(d, "b", false, null, out title));
            Assert.False(Matches(d, "a", false, null, out title));
        }

        // --- NotADemand / IsNotADemand ----------------------------------------

        [Theory]
        [InlineData("VillageNeedsToolsIssueQuest", "_exchangeItem")]
        [InlineData("GangLeaderNeedsToOffloadStolenGoodsIssueQuest", "_stolenTradeGood")]
        [InlineData("LandLordTheArtOfTheTradeIssueQuest", "_selectedItemObject")]
        public void IsNotADemand_RewardFields_AreExcluded(string quest, string field)
        {
            Assert.True(QuestDemands.IsNotADemand(quest, field));
            Assert.Contains(QuestDemands.NotADemand, r => r.QuestType == quest && r.Field == field);
        }

        [Fact]
        public void IsNotADemand_ListHasExactlyTheThreeEntries()
        {
            Assert.Equal(3, QuestDemands.NotADemand.Count);
        }

        [Fact]
        public void IsNotADemand_DemandField_IsNot()
        {
            Assert.False(QuestDemands.IsNotADemand("VillageNeedsToolsIssueQuest", "_requestedTradeGood"));
        }

        [Fact]
        public void IsNotADemand_SameFieldOtherType_IsNot()
        {
            Assert.False(QuestDemands.IsNotADemand("LordNeedsHorsesIssueQuest", "_exchangeItem"));
            Assert.False(QuestDemands.IsNotADemand("ScenarioDeliveryQuest", "_stolenTradeGood"));
        }

        [Fact]
        public void IsNotADemand_OtherFieldOfExcludedType_IsNot()
        {
            Assert.False(QuestDemands.IsNotADemand("GangLeaderNeedsToOffloadStolenGoodsIssueQuest", "_stolenTradeGoodAmount"));
            Assert.False(QuestDemands.IsNotADemand("LandLordTheArtOfTheTradeIssueQuest", "_soldCount"));
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("", "")]
        [InlineData("VillageNeedsToolsIssueQuest", null)]
        [InlineData("VillageNeedsToolsIssueQuest", "")]
        [InlineData(null, "_exchangeItem")]
        [InlineData("", "_exchangeItem")]
        public void IsNotADemand_NullOrEmpty_IsFalse(string quest, string field)
        {
            Assert.False(QuestDemands.IsNotADemand(quest, field));
        }

        [Fact]
        public void ImplicitQuestTypes_EachYieldsDemand()
        {
            Assert.NotEmpty(QuestDemands.ImplicitQuestTypes);
            foreach (string type in QuestDemands.ImplicitQuestTypes)
            {
                Assert.NotEmpty(QuestDemands.Implicit(type, "T"));
            }
        }

        // Throws on enumeration, not on call - Collect must materialise inside its try.
        private static System.Collections.Generic.IEnumerable<QuestDemand> Lazy(string q)
        {
            if (q == "bad") throw new System.InvalidOperationException("boom");
            yield return ItemDemand(q);
        }
    }
}
