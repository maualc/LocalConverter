# LocalConverter 0.2.0

English and Spanish localization and background conversion from File Explorer.

This is a reconstructed source milestone in the new version history. The original development history and installers remain in a separate private repository. No installer is attached to this milestone.

## Build and tests

Windows x64 and .NET 10 SDK are required. Run `dotnet test LocalConverter.slnx --configuration Release`. The source includes `scripts/build-installer.ps1` for local builds; some engines are downloaded and verified at build time. Converted files are processed locally.

See [the releases](https://github.com/maualc/LocalConverter/releases) for version notes and the current validated installer.
