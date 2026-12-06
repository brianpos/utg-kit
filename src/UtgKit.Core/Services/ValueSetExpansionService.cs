using System.Net.Http.Headers;
using System.Text;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using Hl7.Fhir.Specification.Terminology;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace UtgKit.Core.Services;

/// <summary>
/// Expands a ValueSet from local THO resources, falling back to a terminology server.
/// </summary>
public class ValueSetExpansionService
{
    public const int MaximumExpansionCount = 1000;

    private readonly ThoResourceResolver _resolver;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TerminologyServerSettings _settings;
    private readonly ILogger<ValueSetExpansionService> _logger;
    private readonly FhirJsonParser _jsonParser = new();
    private readonly FhirJsonSerializer _jsonSerializer = new();

    public ValueSetExpansionService(
        ThoResourceResolver resolver,
        IHttpClientFactory httpClientFactory,
        IOptions<TerminologyServerSettings> settings,
        ILogger<ValueSetExpansionService> logger)
    {
        _resolver = resolver;
        _httpClientFactory = httpClientFactory;
        _settings = settings.Value;
        _logger = logger;
    }

    /// <summary>
    /// Attempts to expand the given <paramref name="valueSet"/> if it has no
    /// existing expansion and reports where the expansion came from and whether
    /// the configured maximum limited it. The ValueSet is modified in place.
    /// </summary>
    public async Task<ValueSetExpansionResult> TryExpandAsync(ValueSet valueSet, CancellationToken cancellationToken = default)
    {
        if (valueSet.Expansion?.Contains?.Count > 0)
            return ValueSetExpansionResult.NotGenerated;

        try
        {
            var settings = new ValueSetExpanderSettings { ValueSetSource = _resolver };
            var expander = new ValueSetExpander(settings);
            await expander.ExpandAsync(valueSet).ConfigureAwait(false);
            if (LimitExpansion(valueSet.Expansion, out var isSubset))
                return new ValueSetExpansionResult(true, null, isSubset);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not expand ValueSet {Id} locally", valueSet.Id);
        }

        return await TryRemoteExpandAsync(valueSet, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ValueSetExpansionResult> TryRemoteExpandAsync(ValueSet valueSet, CancellationToken cancellationToken)
    {
        var server = _settings.Server?.Trim();
        if (IsRemoteExpansionDisabled(server))
            return ValueSetExpansionResult.NotGenerated;

        if (!TryBuildFhirBaseUrl(server!, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            _logger.LogWarning("Terminology server URL is invalid: {Server}", server);
            return ValueSetExpansionResult.NotGenerated;
        }

        try
        {
            var requestUri = new UriBuilder(new Uri(baseUri, "ValueSet/$expand"))
            {
                Query = $"count={MaximumExpansionCount}"
            };
            var valueSetForExpansion = _jsonParser.Parse<ValueSet>(
                _jsonSerializer.SerializeToString(valueSet));
            valueSetForExpansion.Expansion = null;
            var parameters = new Parameters
            {
                Parameter =
                [
                    new Parameters.ParameterComponent
                    {
                        Name = "valueSet",
                        Resource = valueSetForExpansion
                    },
                    new Parameters.ParameterComponent
                    {
                        Name = "property",
                        Value = new Code("*")
                    },
                    new Parameters.ParameterComponent
                    {
                        Name = "property",
                        Value = new Code("status")
                    }
                ]
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, requestUri.Uri)
            {
                Content = new StringContent(
                    _jsonSerializer.SerializeToString(parameters),
                    Encoding.UTF8,
                    "application/fhir+json")
            };
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/fhir+json"));

            var client = _httpClientFactory.CreateClient("TerminologyServer");
            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var expanded = _jsonParser.Parse<ValueSet>(json);
            LimitExpansion(expanded.Expansion, out var isSubset);
            if (expanded.Expansion?.Contains?.Count is not > 0)
                return ValueSetExpansionResult.NotGenerated;

            valueSet.Expansion = expanded.Expansion;
            return new ValueSetExpansionResult(true, server, isSubset);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not expand ValueSet {Id} using terminology server {Server}", valueSet.Id, server);
            return ValueSetExpansionResult.NotGenerated;
        }
    }

    private static bool TryBuildFhirBaseUrl(string server, out Uri baseUri)
    {
        var trimmed = server.TrimEnd('/') + "/";
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsedUri))
        {
            baseUri = null!;
            return false;
        }

        if (string.IsNullOrEmpty(parsedUri.AbsolutePath.Trim('/')))
        {
            if (Uri.TryCreate($"{trimmed}r4/", UriKind.Absolute, out var fhirUri))
            {
                baseUri = fhirUri;
                return true;
            }

            baseUri = null!;
            return false;
        }

        baseUri = parsedUri;
        return true;
    }

    private static bool IsRemoteExpansionDisabled(string? server) =>
        string.IsNullOrWhiteSpace(server)
        || server.Equals("n/a", StringComparison.OrdinalIgnoreCase)
        || server.Equals("none", StringComparison.OrdinalIgnoreCase)
        || server.Equals("off", StringComparison.OrdinalIgnoreCase)
        || server.Equals("false", StringComparison.OrdinalIgnoreCase);

    private static bool LimitExpansion(ValueSet.ExpansionComponent? expansion, out bool isSubset)
    {
        isSubset = false;
        if (expansion?.Contains is not { Count: > 0 })
            return false;

        var originalCount = CountItems(expansion.Contains);
        var remaining = MaximumExpansionCount;
        expansion.Contains = LimitItems(expansion.Contains, ref remaining);
        var limitedCount = CountItems(expansion.Contains);
        isSubset = originalCount > MaximumExpansionCount
            || limitedCount >= MaximumExpansionCount
            || expansion.Total > limitedCount;
        return expansion.Contains.Count > 0;
    }

    private static int CountItems(IEnumerable<ValueSet.ContainsComponent> items)
    {
        var count = 0;
        foreach (var item in items)
        {
            count++;
            if (item.Contains?.Count > 0)
                count += CountItems(item.Contains);
        }
        return count;
    }

    private static List<ValueSet.ContainsComponent> LimitItems(
        List<ValueSet.ContainsComponent> items,
        ref int remaining)
    {
        var limited = new List<ValueSet.ContainsComponent>();
        foreach (var item in items)
        {
            if (remaining <= 0)
                break;

            remaining--;
            if (item.Contains?.Count > 0)
                item.Contains = LimitItems(item.Contains, ref remaining);
            limited.Add(item);
        }
        return limited;
    }
}
