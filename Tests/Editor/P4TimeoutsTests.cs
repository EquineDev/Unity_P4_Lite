using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Makes sure no setting can make the editor wait more than 3 s for Perforce.</summary>
    internal class P4TimeoutsTests
    {
        private const int k_MaxMainThreadStallMs = 3000;

        [Test]
        public void HardLimit_IsThreeSeconds()
        {
            Assert.LessOrEqual(P4Timeouts.k_MaxMainThreadWaitMs, k_MaxMainThreadStallMs);
        }

        [TestCase(int.MinValue, P4Timeouts.k_MinUserBudgetMs)]
        [TestCase(0, P4Timeouts.k_MinUserBudgetMs)]
        [TestCase(1500, 1500)]
        [TestCase(P4Timeouts.k_MaxMainThreadWaitMs, P4Timeouts.k_MaxMainThreadWaitMs)]
        [TestCase(60000, P4Timeouts.k_MaxMainThreadWaitMs)]
        [TestCase(int.MaxValue, P4Timeouts.k_MaxMainThreadWaitMs)]
        public void ClampUserBudget_KeepsEverySettingInRange(int requested, int expected)
        {
            Assert.AreEqual(expected, P4Timeouts.ClampUserBudget(requested));
        }

        [Test]
        public void Defaults_AreValidSettings()
        {
            foreach (var ms in new[] { P4Timeouts.k_SaveBudgetMs, P4Timeouts.k_MoveDeleteBudgetMs, P4Timeouts.k_UndoCheckoutMs })
            {
                Assert.AreEqual(ms, P4Timeouts.ClampUserBudget(ms), "a default is outside the range users can pick");
            }
        }

        [Test]
        public void SaveHook_StaysWithinItsBudget_ForEveryAllowedSetting()
        {
            // Worst case for the save hook: the whole connection wait is used, then p4 edit gets what's left.
            Assert.LessOrEqual(P4Timeouts.k_SaveMinEditMs, P4Timeouts.k_MinUserBudgetMs);
            for (var budget = P4Timeouts.k_MinUserBudgetMs; budget <= P4Timeouts.k_MaxMainThreadWaitMs; budget += 100)
            {
                var connectionWait = System.Math.Min(P4Timeouts.k_ConnectionWaitMs, budget - P4Timeouts.k_SaveMinEditMs);
                var edit = System.Math.Max(P4Timeouts.k_SaveMinEditMs, budget - connectionWait);

                Assert.GreaterOrEqual(connectionWait, 0);
                Assert.LessOrEqual(connectionWait + edit, k_MaxMainThreadStallMs, $"budget {budget} ms");
            }
        }

        [Test]
        public void MoveDelete_SharesOneBudgetPerOperation()
        {
            // Large enough that earlier tests can't have used it up.
            const int k_Budget = 1000000;
            var before = P4Locks.BurstRemainingMs(k_Budget);

            P4Locks.SpendBurst(250);
            try
            {
                Assert.AreEqual(before - 250, P4Locks.BurstRemainingMs(k_Budget));
                Assert.AreEqual(0, P4Locks.BurstRemainingMs(0), "the remaining budget is never negative");
            }
            finally
            {
                P4Locks.SpendBurst(-250);
            }
        }
    }
}
