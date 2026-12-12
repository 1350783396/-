using Reconciliation.Api.Services;
using Xunit;

namespace Reconciliation.Tests;

public class LicenseServiceTests
{
    [Fact]
    public void TrialLimit_BlocksAfterThreeRuns_UntilActivated()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"lic_test_{Guid.NewGuid():N}.json");
        try
        {
            var svc = new LicenseService(tempFile);
            var code = svc.GetMachineCode();
            Assert.False(string.IsNullOrWhiteSpace(code));

            for (int i = 0; i < 3; i++)
            {
                var (allowed, _) = svc.TryConsumeTrialOrCheckLicense();
                Assert.True(allowed);
            }

            var (fourthAllowed, fourthStatus) = svc.TryConsumeTrialOrCheckLicense();
            Assert.False(fourthAllowed);
            Assert.Equal(0, fourthStatus.TrialRemaining);

            // Wrong key should fail
            var (badSuccess, _) = svc.Activate("PRO-00000-00000-00000-00000");
            Assert.False(badSuccess);

            // Valid key generated for machine code should unlock
            var validKey = svc.ComputeExpectedKey(code);
            var (goodSuccess, goodStatus) = svc.Activate(validKey);
            Assert.True(goodSuccess);
            Assert.True(goodStatus.IsActivated);

            var (afterActivateAllowed, _) = svc.TryConsumeTrialOrCheckLicense();
            Assert.True(afterActivateAllowed);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
