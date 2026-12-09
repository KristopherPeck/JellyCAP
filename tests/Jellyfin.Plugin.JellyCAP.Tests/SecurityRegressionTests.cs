using Jellyfin.Plugin.JellyCAP.Configuration;
using Jellyfin.Plugin.JellyCAP.Models;
using Jellyfin.Plugin.JellyCAP.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Jellyfin.Plugin.JellyCAP.Tests;

[TestClass]
public sealed class SecurityRegressionTests
{
    [TestMethod]
    public void StoredCredentialStaysWithItsProtocolAndEndpoint()
    {
        var configuration = new PluginConfiguration();
        var credential = new SecretStore.StoredCredential
        {
            ApiKey = "synthetic-test-key",
            Destination = SecretStore.GetDestination(configuration)
        };

        configuration.Endpoint = "https://api.openai.com/v1";
        Assert.AreEqual(("synthetic-test-key", "stored"), SecretStore.ResolveStoredCredential(credential, configuration));

        configuration.Endpoint = "https://example.test/v1";
        Assert.AreEqual((string.Empty, "stored-mismatch"), SecretStore.ResolveStoredCredential(credential, configuration));

        configuration.Endpoint = "https://api.openai.com/v1/responses";
        configuration.ProviderType = AiProviderType.Anthropic;
        Assert.AreEqual((string.Empty, "stored-mismatch"), SecretStore.ResolveStoredCredential(credential, configuration));
    }

    [TestMethod]
    public void LegacyStoredCredentialRequiresReentry()
    {
        var configuration = new PluginConfiguration();
        var credential = new SecretStore.StoredCredential { ApiKey = "synthetic-test-key" };

        Assert.AreEqual((string.Empty, "stored-unbound"), SecretStore.ResolveStoredCredential(credential, configuration));
    }

    [TestMethod]
    public void ForcedApprovalCannotApplyDisabledFields()
    {
        var configuration = new PluginConfiguration { GenerateContentRating = false };
        var request = new ApplyProposalRequest { ApplyOverview = true, ApplyContentRating = true, Force = true };

        Assert.ThrowsExactly<DisabledProposalFieldsException>(
            () => MetadataApplicationService.EnsureEnabledFields(request, configuration));

        request.ApplyContentRating = false;
        MetadataApplicationService.EnsureEnabledFields(request, configuration);
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("[]")]
    [DataRow("\"provider error\"")]
    public void NonObjectProviderErrorsDoNotBreakHttpStatusReporting(string body)
    {
        Assert.AreEqual(string.Empty, AiProviderClient.GetSafeProviderErrorDetail(body, "synthetic-test-key"));
    }

    [TestMethod]
    public void ProviderErrorDetailsRedactTheActiveKey()
    {
        const string body = """{"error":{"message":"Invalid credential synthetic-test-key"}}""";

        Assert.AreEqual("Invalid credential [redacted]", AiProviderClient.GetSafeProviderErrorDetail(body, "synthetic-test-key"));
    }
}
