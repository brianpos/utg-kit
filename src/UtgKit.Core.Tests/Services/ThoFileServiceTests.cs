using Hl7.Fhir.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UtgKit.Core.Services;
using Xunit;

namespace UtgKit.Core.Tests.Services;

public class ThoFileServiceTests
{
    private readonly ThoFileService _service;

    public ThoFileServiceTests()
    {
        // Resolve testdata directory relative to the test execution directory
        // bin/Debug/net10.0 -> (5 levels up) -> repo root -> testdata
        var testDataPath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "testdata"));

        var settings = Options.Create(new ThoRepoSettings { Path = testDataPath });
        _service = new ThoFileService(settings, NullLogger<ThoFileService>.Instance);
    }

    [Fact]
    public async System.Threading.Tasks.Task ConcurrentIndexRequests_BuildIndexOnlyOnce()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"utg-kit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPath);

        try
        {
            File.WriteAllText(Path.Combine(tempPath, "CodeSystem-index-test.xml"), """
                <CodeSystem xmlns="http://hl7.org/fhir">
                  <id value="index-test"/>
                  <status value="active"/>
                  <content value="complete"/>
                </CodeSystem>
                """);
            File.WriteAllText(Path.Combine(tempPath, "invalid.xml"), "not xml");

            var service = new ThoFileService(
                Options.Create(new ThoRepoSettings { Path = tempPath }),
                NullLogger<ThoFileService>.Instance);
            var progress = new List<IndexingProgress>();
            var progressLock = new object();
            service.IndexingProgressChanged += item =>
            {
                lock (progressLock)
                    progress.Add(item);
            };

            var requests = Enumerable.Range(0, 8)
                .Select(index => index % 2 == 0
                    ? service.GetCodeSystemIndexAsync()
                    : System.Threading.Tasks.Task.Run(service.GetCodeSystemIndex))
                .ToArray();
            await System.Threading.Tasks.Task.WhenAll(requests);

            lock (progressLock)
            {
                Assert.Single(progress, item => item.ProcessedFiles == 0);
                Assert.Equal(progress.OrderBy(item => item.ProcessedFiles), progress);
                Assert.Equal(2, progress[^1].TotalFiles);
                Assert.Equal(progress[^1].TotalFiles, progress[^1].ProcessedFiles);
            }
        }
        finally
        {
            Directory.Delete(tempPath, true);
        }
    }

    #region CodeSystem - Load All

    [Fact]
    public void GetCodeSystemIndex_ReturnsAllCodeSystems()
    {
        var index = _service.GetCodeSystemIndex();

        // fhir/codeSystems: accepting-patients + 8 encounter/eligibility CodeSystems
        // v2/codeSystems: v2-0001, v2-0002, v2-0003, v2-0004, v2-0006
        Assert.Equal(14, index.Count);
    }

    [Fact]
    public void GetCodeSystemIndex_ContainsExpectedIds()
    {
        var index = _service.GetCodeSystemIndex();
        var ids = index.Select(e => e.Id).ToList();

        Assert.Contains("accepting-patients", ids);
        Assert.Contains("v2-0001", ids);
        Assert.Contains("v2-0002", ids);
        Assert.Contains("v2-0003", ids);
        Assert.Contains("v2-0004", ids);
        Assert.Contains("v2-0006", ids);
    }

    [Fact]
    public void GetCodeSystemIndex_EntriesContainMetadata()
    {
        var index = _service.GetCodeSystemIndex();
        var entry = index.Single(e => e.Id == "accepting-patients");

        Assert.Equal("http://terminology.hl7.org/CodeSystem/accepting-patients", entry.Url);
        Assert.Equal("1.0.0", entry.Version);
        Assert.Equal("AcceptingPatients", entry.Name);
        Assert.Equal("Accepting Patients", entry.Title);
        Assert.Equal(PublicationStatus.Active, entry.Status);
        Assert.Equal(4, entry.ConceptCount);
        Assert.Equal("pa", entry.Owner);
    }

    #endregion

    #region CodeSystem - Load Specific

    [Fact]
    public void LoadCodeSystem_ValidId_ReturnsCodeSystem()
    {
        var cs = _service.LoadCodeSystem("accepting-patients");

        Assert.NotNull(cs);
        Assert.Equal("accepting-patients", cs.Id);
        Assert.Equal("http://terminology.hl7.org/CodeSystem/accepting-patients", cs.Url);
        Assert.Equal(4, cs.Concept.Count);
    }

    [Fact]
    public void LoadCodeSystem_V2Resource_ReturnsCorrectData()
    {
        var cs = _service.LoadCodeSystem("v2-0001");

        Assert.NotNull(cs);
        Assert.Equal("v2-0001", cs.Id);
        Assert.Equal("http://terminology.hl7.org/CodeSystem/v2-0001", cs.Url);
        Assert.Equal("2.0.0", cs.Version);
        Assert.Equal("AdministrativeSex", cs.Name);
    }

    [Fact]
    public void LoadCodeSystem_NonExistentId_ReturnsNull()
    {
        var cs = _service.LoadCodeSystem("non-existent-id");

        Assert.Null(cs);
    }

    [Fact]
    public void GetCodeSystemIndexEntry_ValidId_ReturnsEntry()
    {
        var entry = _service.GetCodeSystemIndexEntry("accepting-patients");

        Assert.NotNull(entry);
        Assert.Equal("accepting-patients", entry.Id);
    }

    [Fact]
    public void GetCodeSystemIndexEntry_NonExistentId_ReturnsNull()
    {
        var entry = _service.GetCodeSystemIndexEntry("does-not-exist");

        Assert.Null(entry);
    }

    [Theory]
    [InlineData(CodeSystemConceptField.Display, "Updated display")]
    [InlineData(CodeSystemConceptField.Definition, "Updated definition")]
    [InlineData(CodeSystemConceptField.Definition, "**Updated** definition\n\n- with a list")]
    public void UpdateCodeSystemConcept_ExistingConcept_PersistsChangedField(
        CodeSystemConceptField field,
        string updatedValue)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"utg-kit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPath);

        try
        {
            var filePath = Path.Combine(tempPath, "CodeSystem-edit-test.xml");
            File.WriteAllText(filePath, """
                <?xml version="1.0" encoding="UTF-8"?>
                <CodeSystem xmlns="http://hl7.org/fhir">
                  <id value="edit-test"/>
                  <url value="http://example.org/CodeSystem/edit-test"/>
                  <status value="draft"/>
                  <content value="complete"/>
                  <concept>
                    <code value="one"/>
                    <display value="Original display"/>
                    <definition value="Original definition"/>
                  </concept>
                </CodeSystem>
                """);

            var service = new ThoFileService(
                Options.Create(new ThoRepoSettings { Path = tempPath }),
                NullLogger<ThoFileService>.Instance);

            service.UpdateCodeSystemConcept("edit-test", "one", field, updatedValue);

            var persisted = service.LoadCodeSystem("edit-test");
            Assert.NotNull(persisted);
            var concept = Assert.Single(persisted.Concept);
            if (field == CodeSystemConceptField.Display)
            {
                Assert.Equal(updatedValue, concept.Display);
                Assert.Equal("Original definition", concept.Definition);
            }
            else
            {
                Assert.Equal("Original display", concept.Display);
                Assert.Equal(updatedValue, concept.Definition);
            }
        }
        finally
        {
            Directory.Delete(tempPath, true);
        }
    }

    [Fact]
    public void SetCodeSystemConceptDeprecated_TogglesStatusPropertyWithoutRemovingConcept()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"utg-kit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPath);

        try
        {
            var filePath = Path.Combine(tempPath, "CodeSystem-status-test.xml");
            File.WriteAllText(filePath, """
                <?xml version="1.0" encoding="UTF-8"?>
                <CodeSystem xmlns="http://hl7.org/fhir">
                  <id value="status-test"/>
                  <status value="active"/>
                  <content value="complete"/>
                  <concept>
                    <code value="one"/>
                    <display value="Concept one"/>
                    <property>
                      <code value="other"/>
                      <valueString value="preserved"/>
                    </property>
                  </concept>
                </CodeSystem>
                """);
            var service = new ThoFileService(
                Options.Create(new ThoRepoSettings { Path = tempPath }),
                NullLogger<ThoFileService>.Instance);

            service.SetCodeSystemConceptDeprecated("status-test", "one", true);

            var deprecated = Assert.Single(service.LoadCodeSystem("status-test")!.Concept);
            Assert.Contains(deprecated.Property, property =>
                property.Code == "status" && property.Value?.ToString() == "deprecated");
            Assert.Contains(deprecated.Property, property => property.Code == "other");

            service.SetCodeSystemConceptDeprecated("status-test", "one", false);

            var restored = Assert.Single(service.LoadCodeSystem("status-test")!.Concept);
            Assert.DoesNotContain(restored.Property, property =>
                property.Code == "status" && property.Value?.ToString() == "deprecated");
            Assert.Contains(restored.Property, property => property.Code == "other");
        }
        finally
        {
            Directory.Delete(tempPath, true);
        }
    }

    [Fact]
    public void UpdateProvenanceEntry_ExistingHistoryRecord_PersistsAllEditableFields()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"utg-kit-{Guid.NewGuid():N}");
        var historyPath = Path.Combine(tempPath, "history");
        Directory.CreateDirectory(historyPath);

        try
        {
            var filePath = Path.Combine(historyPath, "history-edit-test.json");
            File.WriteAllText(filePath, """
                {
                  "resourceType": "Bundle",
                  "id": "history-edit-test",
                  "type": "collection",
                  "entry": [
                    {
                      "resource": {
                        "resourceType": "Provenance",
                        "id": "entry-one",
                        "target": [{ "reference": "CodeSystem/edit-test" }],
                        "recorded": "2025-01-02T13:14:15Z",
                        "activity": {
                          "coding": [{
                            "system": "http://terminology.hl7.org/CodeSystem/v3-DataOperation",
                            "code": "CREATE"
                          }]
                        },
                        "authorization": [{
                          "concept": { "text": "Original detail" }
                        }],
                        "agent": [
                          {
                            "type": {
                              "coding": [{
                                "system": "http://terminology.hl7.org/CodeSystem/provenance-participant-type",
                                "code": "author"
                              }]
                            },
                            "who": { "display": "Original author" }
                          },
                          {
                            "type": {
                              "coding": [{
                                "system": "http://terminology.hl7.org/CodeSystem/provenance-participant-type",
                                "code": "custodian"
                              }]
                            },
                            "who": { "display": "Original custodian" }
                          }
                        ]
                      }
                    }
                  ]
                }
                """);

            var service = new ThoFileService(
                Options.Create(new ThoRepoSettings { Path = tempPath }),
                NullLogger<ThoFileService>.Instance);
            var original = Assert.Single(service.GetResourceHistory("CodeSystem/edit-test"));

            service.UpdateProvenanceEntry(
                "CodeSystem/edit-test",
                original,
                "2026-03-04",
                "UPDATE",
                "Updated author",
                "Updated custodian",
                "Updated detail");

            var updated = Assert.Single(service.GetResourceHistory("CodeSystem/edit-test"));
            Assert.Equal("2026-03-04", updated.Date);
            Assert.Equal("UPDATE", updated.ActivityCode);
            Assert.Equal("Updated author", updated.Author);
            Assert.Equal("Updated custodian", updated.AuthorizingGroup);
            Assert.Equal("Updated detail", updated.Detail);
            Assert.Equal(0, updated.EntryIndex);
        }
        finally
        {
            Directory.Delete(tempPath, true);
        }
    }

    #endregion

    #region ValueSet - Remote Expansion

    [Fact]
    public async System.Threading.Tasks.Task ValueSetExpansionService_LocalFailure_PostsValueSetToTerminologyServer()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"utg-kit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPath);

        try
        {
            var fileService = new ThoFileService(
                Options.Create(new ThoRepoSettings { Path = tempPath }),
                NullLogger<ThoFileService>.Instance);
            var handler = new RecordingHttpMessageHandler("""
                {
                  "resourceType": "ValueSet",
                  "id": "local-test-result",
                  "status": "active",
                  "expansion": {
                    "timestamp": "2026-12-02T00:00:00Z",
                    "total": 1,
                    "contains": [
                      {
                        "system": "http://example.org/CodeSystem/local-system",
                        "code": "local-code",
                        "display": "Local code",
                        "property": [
                          { "code": "status", "valueCode": "active" }
                        ]
                      }
                    ]
                  }
                }
                """);
            var service = new ValueSetExpansionService(
                new ThoResourceResolver(fileService),
                new TestHttpClientFactory(handler),
                Options.Create(new TerminologyServerSettings { Server = "https://tx.example.test" }),
                NullLogger<ValueSetExpansionService>.Instance);
            var valueSet = new ValueSet
            {
                Id = "local-test",
                Url = "http://example.org/ValueSet/local-test",
                Status = PublicationStatus.Active,
                Compose = new ValueSet.ComposeComponent
                {
                    Include =
                    [
                        new ValueSet.ConceptSetComponent
                        {
                            System = "http://example.org/CodeSystem/local-system"
                        }
                    ]
                }
            };

            var expanded = await service.TryExpandAsync(valueSet);

            Assert.True(expanded.WasGenerated);
            Assert.Equal("https://tx.example.test", expanded.Source);
            Assert.False(expanded.IsSubset);
            Assert.Equal(HttpMethod.Post, handler.RequestMethod);
            Assert.Equal("count=1000", handler.RequestUri?.Query.TrimStart('?'));
            Assert.Contains("\"name\":\"valueSet\"", handler.RequestBody);
            Assert.Contains("http://example.org/ValueSet/local-test", handler.RequestBody);
            Assert.Contains("\"name\":\"property\",\"valueCode\":\"*\"", handler.RequestBody);
            Assert.Contains("\"name\":\"property\",\"valueCode\":\"status\"", handler.RequestBody);
            Assert.DoesNotContain("\"expansion\"", handler.RequestBody);
            var expandedConcept = Assert.Single(valueSet.Expansion.Contains);
            Assert.Equal("local-code", expandedConcept.Code);
            Assert.Equal("active", Assert.Single(expandedConcept.Property).Value?.ToString());
        }
        finally
        {
            Directory.Delete(tempPath, true);
        }
    }

    [Fact]
    public async System.Threading.Tasks.Task ValueSetExpansionService_MaximumResult_IsMarkedAsSubset()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"utg-kit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPath);

        try
        {
            var contains = Enumerable.Range(0, ValueSetExpansionService.MaximumExpansionCount)
                .Select(index => $$"""
                    { "system": "http://example.org/CodeSystem/test", "code": "{{index}}" }
                    """);
            var response = $$"""
                {
                  "resourceType": "ValueSet",
                  "status": "active",
                  "expansion": {
                    "timestamp": "2026-12-02T00:00:00Z",
                    "total": 1001,
                    "contains": [{{string.Join(',', contains)}}]
                  }
                }
                """;
            var fileService = new ThoFileService(
                Options.Create(new ThoRepoSettings { Path = tempPath }),
                NullLogger<ThoFileService>.Instance);
            var service = new ValueSetExpansionService(
                new ThoResourceResolver(fileService),
                new TestHttpClientFactory(new RecordingHttpMessageHandler(response)),
                Options.Create(new TerminologyServerSettings { Server = "https://tx.example.test/r4" }),
                NullLogger<ValueSetExpansionService>.Instance);
            var valueSet = new ValueSet
            {
                Id = "large-test",
                Status = PublicationStatus.Active,
                Compose = new ValueSet.ComposeComponent
                {
                    Include = [new ValueSet.ConceptSetComponent { System = "http://example.org/CodeSystem/test" }]
                }
            };

            var result = await service.TryExpandAsync(valueSet);

            Assert.True(result.IsSubset);
            Assert.Equal("https://tx.example.test/r4", result.Source);
            Assert.Equal(ValueSetExpansionService.MaximumExpansionCount, valueSet.Expansion.Contains.Count);
        }
        finally
        {
            Directory.Delete(tempPath, true);
        }
    }

    #endregion

    #region ValueSet - Load All

    [Fact]
    public void GetValueSetIndex_ReturnsAllValueSets()
    {
        var index = _service.GetValueSetIndex();

        // fhir/valueSets: accepting-patients + 5 additional ValueSets
        // v2/valueSets: v2-0001 through v2-0006
        Assert.Equal(12, index.Count);
    }

    [Fact]
    public void GetValueSetIndex_ContainsExpectedIds()
    {
        var index = _service.GetValueSetIndex();
        var ids = index.Select(e => e.Id).ToList();

        Assert.Contains("accepting-patients", ids);
        Assert.Contains("v2-0001", ids);
        Assert.Contains("v2-0002", ids);
        Assert.Contains("v2-0003", ids);
        Assert.Contains("v2-0004", ids);
        Assert.Contains("v2-0005", ids);
        Assert.Contains("v2-0006", ids);
    }

    [Fact]
    public void GetValueSetIndex_EntriesContainMetadata()
    {
        var index = _service.GetValueSetIndex();
        var entry = index.Single(e => e.Id == "accepting-patients");

        Assert.Equal("http://terminology.hl7.org/ValueSet/accepting-patients", entry.Url);
        Assert.Equal("1.0.0", entry.Version);
        Assert.Equal("AcceptingPatients", entry.Name);
        Assert.Equal(PublicationStatus.Active, entry.Status);
        Assert.Equal("pa", entry.Owner);
    }

    #endregion

    #region ValueSet - Load Specific

    [Fact]
    public void LoadValueSet_ValidId_ReturnsValueSet()
    {
        var vs = _service.LoadValueSet("accepting-patients");

        Assert.NotNull(vs);
        Assert.Equal("accepting-patients", vs.Id);
        Assert.Equal("http://terminology.hl7.org/ValueSet/accepting-patients", vs.Url);
    }

    [Fact]
    public void LoadValueSet_ValidId_ComposeIsPresent()
    {
        var vs = _service.LoadValueSet("accepting-patients");

        Assert.NotNull(vs);
        Assert.NotNull(vs.Compose);
        Assert.Single(vs.Compose.Include);
        Assert.Equal("http://terminology.hl7.org/CodeSystem/accepting-patients",
            vs.Compose.Include[0].System);
    }

    [Fact]
    public void LoadValueSet_V2Resource_ReturnsCorrectData()
    {
        var vs = _service.LoadValueSet("v2-0001");

        Assert.NotNull(vs);
        Assert.Equal("v2-0001", vs.Id);
        Assert.Equal("http://terminology.hl7.org/ValueSet/v2-0001", vs.Url);
        Assert.Equal("2.0.0", vs.Version);
        Assert.Equal("Hl7VSAdministrativeSex", vs.Name);
    }

    [Fact]
    public void LoadValueSet_NonExistentId_ReturnsNull()
    {
        var vs = _service.LoadValueSet("non-existent-id");

        Assert.Null(vs);
    }

    [Fact]
    public void GetValueSetIndexEntry_ValidId_ReturnsEntry()
    {
        var entry = _service.GetValueSetIndexEntry("v2-0001");

        Assert.NotNull(entry);
        Assert.Equal("v2-0001", entry.Id);
    }

    [Fact]
    public void GetValueSetIndexEntry_NonExistentId_ReturnsNull()
    {
        var entry = _service.GetValueSetIndexEntry("does-not-exist");

        Assert.Null(entry);
    }

    #endregion

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false);
    }

    private sealed class RecordingHttpMessageHandler(string responseJson) : HttpMessageHandler
    {
        public HttpMethod? RequestMethod { get; private set; }
        public Uri? RequestUri { get; private set; }
        public string RequestBody { get; private set; } = "";

        protected override async System.Threading.Tasks.Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestMethod = request.Method;
            RequestUri = request.RequestUri;
            RequestBody = request.Content is null
                ? ""
                : await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, System.Text.Encoding.UTF8, "application/fhir+json")
            };
        }
    }
}
