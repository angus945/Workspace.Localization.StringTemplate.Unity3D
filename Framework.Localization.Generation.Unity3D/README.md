# Framework.Localization.Generation.Unity3D

Editor-only optional workflow for **static localized text generation**. The caller selects a current Localization catalog, supplies a fingerprint of its admitted external snapshot, explicit template-to-authored-key bindings, localized name-table bindings and typed static output requests. The workflow owns source load, exact locale resolution, typed worksheet mapping, one compilation per configured locale, complete rendering, and the detached generation result. Generation itself performs no remote operations or writes. It does not evaluate gameplay rules or publish native assets.

## Independent settings source

Register `StringTemplateAuthoring(source, provider, saveAddress)` in the project's authoring session.
The panel declares `LocalizationSourceGroup.Integration` and supports independent download and review.
Supply `StringTemplateSource(id, directory, readAddress)` with a unique stable ID and a dedicated
directory, independent of any catalog. Use the same source for every consuming generator.
The project persists the address. The provider owns credential selection. The panel exposes
configuration, download, review and cancellation only. Its `SourceChanged` event signals address
or accepted workbook changes to consumers.

`PreviewAsync` reads FormatDefinition and StyleDefinition, checks both identities, maps definitions,
and compiles the format and style rules. No files are written. `ConfirmAsync` rereads the two
sheets with the same provider, checks settings, credentials and destination, and replaces
`template-workbook.json` with readback and rollback. Unchanged data needs no replacement.
Schema 2 binds the workbook fingerprint to its source ID, address, spreadsheet and both worksheet
hashes and rows. A catalog-owned v1 file must be migrated through a reviewed download and comparison.
Generation combines this file with the accepted terms via `LocalizationTemplateSources.Load(context, source)`.
Before writing a native result, use `LocalizationTemplateSources.RequireCurrentGeneratedPublication(plan,
source, currentGenerationInputFingerprint, previouslyOwnedKeys)` to verify both inputs again.

## Use

`LocalizationGeneration.Generate(snapshot, admittedInputFingerprint, templates, names, requests, untranslatedLabel)`

- `LocalizedTemplateBinding`: engine TemplateId, canonical text key and existing TemplateComponentBinding objects. The same explicit composite structure is used for each locale; translated templates may reorder references. The optional exact scalar ReferenceStyles mapping applies a caller-selected StyleId only to matching unstyled references; explicit authored styles are preserved. The generator does not infer the product semantics that select the style.
- `LocalizedNameTableBinding`: engine table identity and mapping from opaque lookup IDs to canonical text keys. Each locale gets a real engine NameTable with exact localized text.
- `StaticLocalizationRequest`: output key, TemplateId and existing immutable ParameterValues from the caller's formal admission. No second gameplay parameter parser.
- `LocalizationGenerationBatch`: one complete batch with source identity, input fingerprint, configured locales and successful engine PresentationRenderResult values. Rendered styled text and leaf occurrence provenance are retained without a parallel representation.

Download is an explicit operation of StringTemplateAuthoring. Generation takes the accepted local snapshot. Missing translation values are explicitly publishable as `untranslatedLabel [authored-key]`; they are never written to canonical authoring. Missing name values appear at their exact lookup occurrence. A missing template (including a component) produces a literal diagnostic for the affected root; the authored source is used for structural and typed validation only and is never emitted in place of the translation. A missing authored identity or source text, malformed workbook, compiler error, or failed render still prevents any batch from being returned. `ResolveLocalizedText` applies the same exact-locale policy to product literal names/fixed text. An empty request set is an explicit complete empty output set, not a fallback. The caller supplies only the requested complete catalog generation scope.

FormatDefinition columns: FormatId, RuleId, StaticParameters. StyleDefinition columns: StyleId, Color, Bold, Italic, Underline, Strikethrough, SizeScale, ExtraTags. Source row identity is retained. Blank unchecked rows and optional trailing empty cells are accepted as worksheet shape; bool values use TRUE/FALSE/empty and decimals are invariant. Preview is not semantic input. Existing compiler validates identities, converters, styles, explicit composite graph, and references. The optional condition-based Composite worksheet is not a supported authoring grammar. No locale alias or conditional expression language is introduced. This version uses the engine's default converter registry and existing invariant numeric policy.

Fingerprint covers actual explicit mappings, typed parameters, admitted external snapshot identity, source identity and generation contract. Native publication must re-resolve current inputs and use the source-aware Authoring admission; a successful render is not a native receipt. Terminal serialization and publication candidate wiring are provided by the TMP entry below.

## Dependencies

The adopter supplies the declared Editor Authoring Framework, StringTemplate Presentation Framework, Rendering and Styling Modules, and its existing Diagnostics Module. The workspace adds no product/runtime dependencies, no copied dependency source and no Workspace assembly. Ordinary Localization source installation does not include this optional workspace.

## Validation

The candidate must compile in an actual Unity Editor composition with compatible dependencies. Verify exact-locale missing-value markers, genuine error all-or-nothing generation, deterministic fingerprinting and preserved occurrences. Source commit is not proof of compilation or native publication.

## TMP terminal publication candidate

`TmpLocalizationGeneration.PreparePublication(batch, previouslyOwnedKeys)` converts the entire batch's admitted StyledText into TMP markup. The terminal output includes the plain text, literal-safe markup, a plain UTF-16 code unit → markup source UTF-16 index map, and the original engine reference occurrences (including repeated/composite leaf references). A literal opener is isolated, not treated as a tag. Only admitted local style properties produce markup. Use TMP rich text enabled and parse-control-characters disabled; actual TMP parser/character-index behavior requires native validation. Source coordinates are **not** glyph indices. Consumers resolve actual TMP character indices using the native text information.

The candidate couples its exact terminal outputs with the existing GeneratedLocalizationPublicationPlan. Its generation fingerprint includes the actual generation input, all locale outputs, coordinate maps and reference provenance. Source-aware admission rechecks the accepted template workbook, canonical inputs, ownership and locale coverage; it does not write or mutate anything. To publish, a native target must re-resolve current external input and metadata (regenerate the candidate as needed), call the integration’s source-aware current check with the fresh generation fingerprint, and verify destination ownership and native asset state before writing. Do not pass a stale candidate's own fingerprint as proof of current external input.

Product-specific tooltip meaning and semantic IDs are not inferred by this framework. The exact occurrences retain the root parameter IDs for a later product mapping. The product must include any additionally published tooltip metadata in its approved generation/asset contract; this candidate alone does not guarantee atomic native I2+metadata publication. No TMP component, font asset, Runtime assembly, or native write is introduced by this Editor-only component.

### Focused invariant tests

The Editor test assembly uses the actual Authoring session, canonical source and public worksheet binding with a synthetic workbook; it does not add a production test hook. It protects cross-locale atomicity (including a failure after the first locale has rendered), literal/coordinate preservation, deterministic fingerprints of actual typed parameters and source, and typed worksheet admission. It does not repeat the template engine's complete compiler test matrix or use any product-authored values.

Use the adopting Unity Editor composition to execute the filter `LocalizationGenerationInvariantTests`. These tests exercise the terminal source contract, not real TMP glyph rendering, real Google Sheets or native I2 publication. The actual TMP text/character information and font behavior must be checked separately.
