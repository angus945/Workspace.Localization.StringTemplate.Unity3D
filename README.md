# Workspace.Localization.StringTemplate.Unity3D

Optional Unity Editor integration for localization generation using StringTemplate. This workspace is a source/version container, not a runtime assembly.

The production component is `Framework.Localization.Generation.Unity3D`. It consumes accepted Localization authoring sources and explicitly supplied static presentation parameters, and uses the existing StringTemplate compiler and renderer. Ordinary localization authoring and player locale selection do not depend on this workspace.

External sources are supplied by the adopting host. No dependency checkout, product data, credentials, or automatic build workflow is embedded here. See the component README on the implementation branch for its public contracts and verification boundary.
