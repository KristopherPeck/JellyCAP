using Jellyfin.Plugin.JellyCAP.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Jellyfin.Plugin.JellyCAP.Tests;

[TestClass]
public sealed class CollectionReleaseMetadataTests
{
    [TestMethod]
    public void UsesExactDateFromEarliestMemberEvenWhenCalendarYearDiffers()
    {
        var release = new DateTime(2003, 9, 12, 0, 0, 0, DateTimeKind.Utc);
        var result = CollectionContextService.CalculateReleaseMetadata(
            [(2002, release), (2003, release.AddDays(-1))]);

        Assert.AreEqual<int?>(2002, result.Year);
        Assert.AreEqual<DateTime?>(release, result.PremiereDate);
    }

    [TestMethod]
    public void LeavesDateEmptyWhenOnlyLaterMembersHaveAnExactDate()
    {
        var release = new DateTime(2003, 9, 12, 0, 0, 0, DateTimeKind.Utc);
        var result = CollectionContextService.CalculateReleaseMetadata(
            [(2003, release), (2002, null)]);

        Assert.AreEqual<int?>(2002, result.Year);
        Assert.IsNull(result.PremiereDate);
    }
}
