# UTG Kit

The toolkit for Universal Terminology Governance — streamlining the process of creating and managing terminology artifacts for [terminology.hl7.org](https://terminology.hl7.org) (THO).

Replicating a simulator of https://terminology.hl7.org/index.html to help with local development of that site.

## Quick Start

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download).
2. Install UTG Kit as a global .NET tool:

   ```bash
   dotnet tool install --global UtgKit
   ```

3. Clone the [THO repository](https://github.com/HL7/UTG), then start UTG Kit from its terminology source directory:

   ```bash
   cd path/to/UTG/input/sourceOfTruth
   utgkit
   ```

   UTG Kit uses the current working directory as the repository path by default. To launch it from another directory, provide the path explicitly:

   ```bash
   utgkit --repo C:/path/to/UTG/input/sourceOfTruth
   ```

4. Open the address shown in the console, normally `http://localhost:5000` or the address supplied with `--urls`.

The site indexes the THO repository on first load and displays progress while the index is built. Browse CodeSystems, ValueSets, and ConceptMaps, then leave UTG Kit running while working in your source editor; external file changes are detected automatically.

To update an existing installation:

```bash
dotnet tool update --global UtgKit
```

Use `utgkit --help` to see the available command-line options.

## What It Does

UTG Kit provides contributors to the UTG process with tools to manage THO terminology artifacts (CodeSystems, ValueSets, ConceptMaps):

* **Site Simulator** — browse and preview CodeSystems, ValueSets, and ConceptMaps using a local simulation of terminology.hl7.org.
* **Inline CodeSystem Authoring** — edit concept displays and Markdown definitions, then save changes directly to the source XML or JSON resource.
* **Concept Lifecycle** — deprecate a concept without deleting it, and restore it when needed.
* **Import** — import CodeSystems and ValueSets from FHIR publications, including referenced CodeSystems, with automatic manifest and provenance updates.
* **Resource History** — view, add, and edit provenance-based history records for CodeSystems and ValueSets.
* **ValueSet Expansion** — expand ValueSets from local CodeSystems, with an optional terminology-server fallback and a 1,000-concept display limit.
* **Live File Watching** — automatically refresh the in-memory index when XML or JSON files change externally.
* **Rendering Manifest Management** — add or remove resources from rendering groups such as `fhir`, `v2`, and `v3`.
* **XML and JSON Views** — inspect the serialized source representation of supported FHIR resources.

This does not replace the UTG governance process — it streamlines the creation and management of artifacts. You still submit changes through the standard review and approval workflow.

## Why Now?

A large volume of content is being migrated from the HL7 core specification into THO. This process is time-consuming and error-prone. UTG Kit makes it easier for contributors to manage their artifacts at scale.

## Supported Artifact Types

* CodeSystems in XML format
* ValueSets in XML format
* ConceptMaps in XML format
* Bundles in JSON format (containing Provenance resources for change history)
* Lists in XML format (including rendering manifests)

## Site Simulator Pages

* **Home** — index status, quick links to import actions
* **Code Systems** — searchable list of all CodeSystems with detail view (metadata, concepts, XML/JSON tabs, resource history)
* **Value Sets** — searchable list of all ValueSets with detail view (metadata, compose/expansion, XML/JSON tabs, resource history)
* **Concept Maps** — searchable list of all ConceptMaps with source/target scope display
* **Import CodeSystem** — download a CodeSystem from a FHIR publication URL, save to THO repo, update manifest, append provenance
* **Import ValueSet** — download a ValueSet (and optionally its referenced CodeSystems) from a FHIR publication URL

## Core Services

* **`ThoFileService`** — reads/writes FHIR resources from the local THO repo clone; maintains an in-memory index of all resource metadata for fast lookups; supports incremental re-indexing and file-watcher suppression during imports.
* **`ThoFileWatcher`** — background service watching the THO directory for `.xml`/`.json` changes with debounced incremental index updates.
* **`ThoResourceResolver`** — implements Firely's `IAsyncResourceResolver` to resolve CodeSystems and ValueSets by canonical URL from the local repo.
* **`ValueSetExpansionService`** — expands ValueSets using the Firely SDK's `ValueSetExpander` with the local THO repository as the source.
* **`ImportCodeSystemService`** — downloads a CodeSystem from a FHIR publication, saves it as XML, updates the rendering manifest, and appends a provenance entry.
* **`ImportValueSetService`** — downloads a ValueSet (and optionally referenced CodeSystems), saves to the repo, and tracks provenance.

## Technical Architecture

* **Blazor Server** (.NET 10) — single-process web app with interactive server-side rendering
* **Firely .NET SDK** (`Hl7.Fhir.R5` v5.13.2) — FHIR resource parsing, serialization, and validation
* **File system storage** — reads/writes directly from the local THO repo clone (source of truth)
* **File watcher** — `ThoFileWatcher` background service detects changes and incrementally updates the in-memory index
* **No separate frontend build** — one language (C#), one build system (`dotnet`)

## Project Structure

```
src/
├── UtgKit.Web/            # Blazor Server app packaged as the utgkit dotnet tool
│   └── Components/        # Razor components (Pages, Layout, shared)
├── UtgKit.Core/           # Shared domain logic (FHIR parsing, indexing, import, history)
│   └── Services/          # ThoFileService, ImportCodeSystemService, ImportValueSetService, etc.
├── UtgKit.Cli/            # CLI tools (in progress)
├── UtgKit.Core.Tests/     # xUnit tests for domain logic
├── UtgKit.Web.Tests/      # bUnit component tests
└── UtgKit.sln
docs/                      # Project documentation
.github/                   # CI/CD, copilot instructions
```

## Running UTG Kit

### Prerequisites

* [.NET 10 SDK](https://dotnet.microsoft.com/download)
* A local clone of the [THO repository](https://github.com/HL7/UTG)

### Start from the THO source directory

```bash
cd C:/path/to/UTG/input/sourceOfTruth
utgkit
```

UTG Kit can also be started from anywhere when the repository path is supplied explicitly:

```bash
utgkit --repo C:/path/to/UTG/input/sourceOfTruth
```

Choose a different listening address with `--urls`:

```bash
utgkit --repo C:/path/to/UTG/input/sourceOfTruth --urls http://localhost:5099
```

### Command-line options

| Option | Description |
| --- | --- |
| `-r <path>`, `--repo <path>` | Path to the THO source-of-truth directory. Defaults to the current working directory. |
| `--urls <url>` | Listening URL or comma-separated URLs. |
| `-tx <url>`, `--tx <url>` | Terminology server used when local ValueSet expansion cannot be completed. Defaults to `https://tx.fhir.org`. |
| `--no-tx` | Disable the remote terminology expansion fallback. Equivalent to `--tx n/a`. |
| `--ThoRepo:Path <path>` | Canonical configuration key for the repository path. |
| `--Terminology:Server <url>` | Canonical configuration key for the terminology server. |
| `-h`, `--help` | Show command-line help. |

Examples:

```bash
# Listen on a different port
utgkit --repo C:/path/to/UTG/input/sourceOfTruth --urls http://localhost:5099

# Use a different terminology server
utgkit --repo C:/path/to/UTG/input/sourceOfTruth --tx https://tx.example.org/r4

# Do not use a remote terminology server
utgkit --repo C:/path/to/UTG/input/sourceOfTruth --no-tx
```

The canonical values can also be supplied through environment variables using .NET configuration naming, for example `ThoRepo__Path` and `Terminology__Server`. Command-line values take precedence.

Remote expansions are requested using the locally loaded ValueSet definition and are limited to 1,000 returned concepts. Any truncated display is identified as a subset.

### Update or uninstall

```bash
dotnet tool update --global UtgKit
dotnet tool uninstall --global UtgKit
```

For source builds and contributor workflows, see [Development](docs/development.md).
