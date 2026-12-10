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
    public void EnvironmentReferenceRequiresMatchingNameProtocolAndEndpoint()
    {
        var configuration = new PluginConfiguration { ApiKeyEnvironmentVariable = "JELLYCAP_TEST_KEY" };
        Assert.IsFalse(SecretStore.MatchesEnvironmentBinding(null, configuration));

        var credential = new SecretStore.StoredCredential
        {
            EnvironmentVariable = configuration.ApiKeyEnvironmentVariable,
            EnvironmentDestination = SecretStore.GetDestination(configuration)
        };
        Assert.IsTrue(SecretStore.MatchesEnvironmentBinding(credential, configuration));
        Assert.AreEqual(string.Empty, credential.ApiKey);

        configuration.ApiKeyEnvironmentVariable = "JELLYCAP_OTHER_KEY";
        Assert.IsFalse(SecretStore.MatchesEnvironmentBinding(credential, configuration));
        configuration.ApiKeyEnvironmentVariable = credential.EnvironmentVariable!;

        configuration.Endpoint = "https://example.test/v1";
        Assert.IsFalse(SecretStore.MatchesEnvironmentBinding(credential, configuration));
        configuration.Endpoint = "https://api.openai.com/v1/responses";
        configuration.ProviderType = AiProviderType.Anthropic;
        Assert.IsFalse(SecretStore.MatchesEnvironmentBinding(credential, configuration));
    }

    [TestMethod]
    [DataRow("""{"overview":"synthetic-test-key"}""")]
    [DataRow("""{"warnings":["synthetic\u002dtest\u002dkey"]}""")]
    [DataRow("""{"tags":["synthetic-test-key"]}""")]
    public void GeneratedMetadataCannotContainTheActiveKey(string response)
    {
        const string key = "synthetic-test-key";
        var exception = Assert.ThrowsExactly<InvalidOperationException>(
            () => { AiProviderClient.ParseGeneratedMetadata(response, key); });

        Assert.IsFalse(exception.ToString().Contains(key, StringComparison.Ordinal));
    }

    [TestMethod]
    public void KeylessProviderCanReturnGeneratedMetadata()
    {
        var metadata = AiProviderClient.ParseGeneratedMetadata("""{"overview":"A short overview."}""", string.Empty);

        Assert.AreEqual("A short overview.", metadata.Overview);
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
