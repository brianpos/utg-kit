# Development

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A local clone of the [THO repository](https://github.com/HL7/UTG)

## Build and run from source

```bash
git clone https://github.com/brianpos/utg-kit.git
cd utg-kit/src
dotnet build
dotnet test
dotnet run --project UtgKit.Web -- --repo C:/path/to/UTG/input/sourceOfTruth
```

The same command-line options documented in the main README are accepted after `--`.
