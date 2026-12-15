using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for <see cref="P4RefreshThrottle"/>.</summary>
    internal class P4RefreshThrottleTests
    {
        private const int k_Focus = P4Timeouts.k_DefaultFocusRefreshSeconds;     // 30
        private const int k_Periodic = P4Timeouts.k_DefaultPeriodicRefreshSeconds; // 120

        // Creates a throttle that last refreshed at this time.
        private static P4RefreshThrottle RefreshedAt(double time)
        {
            var throttle = new P4RefreshThrottle();
            throttle.OnRefreshed(time);
            return throttle;
        }

        [Test]
        public void Focus_LongAfterTheLastRefresh_RefreshesNow()
        {
            var throttle = RefreshedAt(1000);

            Assert.IsTrue(throttle.OnFocusGained(1000 + k_Focus, k_Focus));
            Assert.IsFalse(throttle.FocusPending);
        }

        [Test]
        public void Focus_SoonAfterTheLastRefresh_LeavesOneRefreshPending()
        {
            var throttle = RefreshedAt(1000);

            Assert.IsFalse(throttle.OnFocusGained(1010, k_Focus));
            Assert.IsTrue(throttle.FocusPending);

            Assert.IsFalse(throttle.Tick(1020, k_Focus, k_Periodic), "too early");
            Assert.IsTrue(throttle.Tick(1000 + k_Focus, k_Focus, k_Periodic), "runs once the interval has passed");
            Assert.IsFalse(throttle.FocusPending);
            Assert.IsFalse(throttle.Tick(1000 + k_Focus + 1, k_Focus, k_Periodic), "only once");
        }

        [Test]
        public void FocusLost_DropsThePendingRefresh()
        {
            var throttle = RefreshedAt(1000);
            throttle.OnFocusGained(1010, k_Focus);

            throttle.OnFocusLost();

            Assert.IsFalse(throttle.FocusPending);
            Assert.IsFalse(throttle.Tick(1000 + k_Focus, k_Focus, k_Periodic));
        }

        [Test]
        public void OperationRefresh_SatisfiesAPendingFocusRefresh_AndIsNeverThrottled()
        {
            var throttle = RefreshedAt(1000);
            throttle.OnFocusGained(1010, k_Focus);

            throttle.OnRefreshed(1015); // e.g. after a checkout

            Assert.IsFalse(throttle.FocusPending);
            Assert.IsFalse(throttle.Tick(1000 + k_Focus, k_Focus, k_Periodic));
        }

        [Test]
        public void Periodic_FiresEveryInterval_CountingFromTheLastRefreshOfAnyKind()
        {
            var throttle = RefreshedAt(1000);

            Assert.IsFalse(throttle.Tick(1000 + k_Periodic - 1, k_Focus, k_Periodic));
            Assert.IsTrue(throttle.Tick(1000 + k_Periodic, k_Focus, k_Periodic));

            throttle.OnRefreshed(1000 + k_Periodic + 50);
            Assert.IsFalse(throttle.Tick(1000 + 2 * k_Periodic, k_Focus, k_Periodic), "restarted by the later refresh");
        }

        [Test]
        public void TenQuickAltTabs_GiveAtMostOneRefreshNow_PlusOneAfterwards()
        {
            // Alt-tab 10 times in 20 s, then stay in Unity.
            var throttle = RefreshedAt(1000);
            int refreshes = 0;
            double now = 1000 + k_Focus;
            for (int i = 0; i < 10; i++)
            {
                if (throttle.OnFocusGained(now, k_Focus))
                {
                    refreshes++;
                    throttle.OnRefreshed(now);
                }
                now += 1;
                if (throttle.Tick(now, k_Focus, k_Periodic))
                {
                    refreshes++;
                    throttle.OnRefreshed(now);
                }
                throttle.OnFocusLost();
                now += 1;
            }
            Assert.AreEqual(1, refreshes, "only the first focus refreshes at once");

            // Back in Unity for good.
            Assert.IsFalse(throttle.OnFocusGained(now, k_Focus));
            for (double t = now; t < now + k_Focus; t += 0.5)
            {
                if (throttle.Tick(t, k_Focus, k_Periodic))
                {
                    refreshes++;
                    throttle.OnRefreshed(t);
                }
            }
            Assert.AreEqual(2, refreshes, "plus exactly one shortly after you stop");
        }

        [Test]
        public void Minimums_AreBelowTheDefaults()
        {
            Assert.LessOrEqual(P4Timeouts.k_MinFocusRefreshSeconds, P4Timeouts.k_DefaultFocusRefreshSeconds);
            Assert.LessOrEqual(P4Timeouts.k_MinPeriodicRefreshSeconds, P4Timeouts.k_DefaultPeriodicRefreshSeconds);
            Assert.AreEqual(5, P4Timeouts.k_MinFocusRefreshSeconds);
            Assert.AreEqual(30, P4Timeouts.k_MinPeriodicRefreshSeconds);
        }
    }
}
