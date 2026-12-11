# Framework.Localization.Generation.Unity3D

Editor-only optional workflow for **static localized text generation**. The caller selects a current Localization catalog, supplies a fingerprint of its admitted external snapshot, explicit template-to-authored-key bindings, localized name-table bindings and typed static output requests. The workflow owns source load, exact locale resolution, typed worksheet mapping, one compilation per configured locale, complete rendering, and the detached generation result. It never evaluates gameplay rules, writes authoring data, downloads files, or publishes native assets.

## Use

`LocalizationGeneration.Generate(context, admittedInputFingerprint, templates, names, requests)`

- `LocalizedTemplateBinding`: engine TemplateId, canonical text key and existing TemplateComponentBinding objects. The same explicit composite structure is used for each locale; translated templates may reorder references.
- `LocalizedNameTableBinding`: engine table identity and mapping from opaque lookup IDs to canonical text keys. Each locale gets a real engine NameTable with exact localized text.
- `StaticLocalizationRequest`: output key, TemplateId and existing immutable ParameterValues from the caller's formal admission. No second gameplay parameter parser.
- `LocalizationGenerationBatch`: one complete batch with source identity, input fingerprint, configured locales and successful engine PresentationRenderResult values. Rendered styled text and leaf occurrence provenance are retained without a parallel representation.

Download is an independent explicit operation of the Authoring Framework. Generation synchronously loads its accepted local source. A missing source or exact required translation, malformed workbook, compiler error, or failed render prevents any batch from being returned. An empty request set is an explicit complete empty output set, not a fallback. The caller supplies only the requested complete catalog generation scope.

FormatDefinition columns: FormatId, RuleId, StaticParameters. StyleDefinition columns: StyleId, Color, Bold, Italic, Underline, Strikethrough, SizeScale, ExtraTags. Source row identity is retained. Blank unchecked rows and optional trailing empty cells are accepted as worksheet shape; bool values use TRUE/FALSE/empty and decimals are invariant. Preview is not semantic input. Existing compiler validates identities, converters, styles, explicit composite graph, and references. The optional condition-based Composite worksheet is not a supported authoring grammar. No locale alias or conditional expression language is introduced. This version uses the engine's default converter registry and existing invariant numeric policy.

Fingerprint covers actual explicit mappings, typed parameters, admitted external snapshot identity, source identity and generation contract. Native publication must re-resolve current inputs and use the source-aware Authoring admission; a successful render is not a native receipt. Terminal serialization and publication candidate wiring follow in the next implementation slice.

## Dependencies

The adopter supplies the declared Editor Authoring Framework, StringTemplate Presentation Framework, Rendering and Styling Modules, and its existing Diagnostics Module. The workspace adds no product/runtime dependencies, no copied dependency source and no Workspace assembly. Ordinary Localization source installation does not include this optional workspace.

## Validation

The candidate must compile in an actual Unity Editor composition with compatible dependencies. Verify strict per-locale resolution, cross-locale all-or-nothing generation, deterministic fingerprinting and preserved occurrences. Source commit is not proof of compilation or native publication.
