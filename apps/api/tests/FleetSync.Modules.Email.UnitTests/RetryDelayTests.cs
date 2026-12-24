using FleetSync.Modules.Email.Infrastructure.Delivery;

namespace FleetSync.Modules.Email.UnitTests;

/// <summary>
/// The wait before the next attempt (<see cref="EmailDispatchWorker.ComputeRetryDelay"/>): the base delay times 4 per
/// earlier attempt, capped at one hour, plus up to 20 % (at most 30 s) of random jitter so retries don't line up.
/// </summary>
public class RetryDelayTests
{
    [Theory]
    [InlineData(1, 30, 30, 36)]       // 30 s + up to 6 s
    [InlineData(2, 30, 120, 144)]     // 2 min + up to 24 s
    [InlineData(3, 30, 480, 510)]     // 8 min + up to 30 s
    [InlineData(4, 30, 1920, 1950)]   // 32 min + up to 30 s
    [InlineData(5, 30, 3600, 3630)]   // capped at 1 h
    [InlineData(20, 30, 3600, 3630)]  // still capped, no overflow
    [InlineData(0, 30, 30, 36)]       // a zero count is treated as the first attempt
    [InlineData(1, 1, 1, 2)]          // jitter is at least 0–1 s
    public void Grows_four_times_per_attempt_with_a_cap_and_jitter(int attempt, int baseSeconds, int min, int max)
    {
        for (var i = 0; i < 50; i++)
        {
            var seconds = EmailDispatchWorker.ComputeRetryDelay(attempt, baseSeconds).TotalSeconds;
            Assert.InRange(seconds, min, max);
        }
    }
}
