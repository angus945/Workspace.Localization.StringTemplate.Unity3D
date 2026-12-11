# Workspace.Localization.StringTemplate.Unity3D

Optional Unity Editor integration for localization generation using StringTemplate. This workspace is a source/version container, not a runtime assembly.

- [Framework.Localization.Generation.Unity3D](Framework.Localization.Generation.Unity3D/README.md): accepted Localization source → exact-locale StringTemplate compile/render → detached output.

External dependencies are supplied by the adopting host. No nested dependency checkout, product data, credentials, or automatic build workflow is embedded here. Ordinary localization authoring and player locale selection do not depend on this workspace.
