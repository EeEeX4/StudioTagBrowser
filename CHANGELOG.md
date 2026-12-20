# Changelog

## KKS compatibility build

- KK remains the primary development and test environment. KKS is experimental and compatibility is not guaranteed.
- Build either game from the same sources with build.ps1 -Target KK or -Target KKS. Each game uses its own API, Sideloader, Unity and SharpZipLib assemblies.
- Shared annotations require matching item identity. Coverage varies between games.

## 1.0.0

First public release, based on the 0.31.0 baseline.

- Browse by category, author or MOD. Build personal collections and edit tags in batches.
- Search original names, existing translations and aliases with multi-term inclusion and exclusion.
- Generate local thumbnails and open HD or interactive 3D previews on demand.
- Review newly added and updated assets with configurable read status.
- Switch between English, Simplified Chinese, Japanese and Korean in the browser and optional tagging manager.
- Includes 57,315 shared annotations, the corresponding project source, GPL-3.0 license and third-party notices. No extra thumbnail library is included.
