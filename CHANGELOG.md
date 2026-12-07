# Changelog

All notable changes to this project are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)
and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- Custom dialects and views at runtime, in the format of auditfile-spec: `Auditfile.Dialects.Add(version, json)` and
  `Auditfile.Views.Add(json)` (text or stream), with `Remove` and `Clear` (`DialectRegistry`, `ViewRegistry`). They appear
  after the built-in ones in `AuditfileVersion.Dialects`, `Views` and `FindView`.
- XAF 3.1 and 3.2.1: `AuditfileVersion.Financial.V3_1` and `V3_2_1`. The 3.2.1 XSD has no keys or references, so a
  3.2.1 file gets no reference checks (XAF-R003).
- Streaming reader for XAF 3.2: version resolution (forced, registry, alias, resolver), scan and load phases, XSD validation with the built-in XSD.
- Table mapping from the generated manifest, typed values, ids, parents, ordinals and source parts.
- Version constants for every registry entry: `Financial`, `CashRegister`, `TaxiOnboardComputer`, `TripRegistration`, `Payroll`.
- Stream-only sources: `AuditfileSource.FromStream`, `FromStreams`, `FromFactory`, `FromFactories`. The reader never touches the file system.
- Split audit files, dialect corrections, key and reference checks, XAF business rules.
- `ISink`, `AuditfileSchema` with JSON round-trip (an unknown `formatVersion`, column type or source is refused).
- Packages `XmlAuditfile` (namespace `XmlAuditfile`) and `XmlAuditfile.Memory` with `MemorySink`. Types used every day (`TextLanguage`, `ColumnType`) are in the root namespace; the rest of the definitions in `XmlAuditfile.Definitions`.
- Typed row accessors: `GetString`, `GetDecimal`, `GetInteger`, `GetDate`, `GetDateTime`, `GetTime`, `GetBoolean`, `TryGetValue`, also with a `SchemaColumn` looked up once.
- Report counts per severity that include diagnostics left out of a full list (`HasErrors`, `HasFatal`, `IsTruncated`); errors take the place of infos and warnings.
- Cancellation in the scan phase; `Scan` and `Open` take a `CancellationToken`.
- XAF-S006 (missing required field) in unverified mode; XAF-X004 for a part of a split file in another encoding than the first part.
- Native AOT compatible on net10.0; no package dependencies.
- Views from auditfile-spec (`AuditfileVersion.Views`, `ViewDefinition.Run`, `MemorySink.Run`): trial balance, ledger entries and more, with parameters and diagnostics XAF-Q001/Q002.
- Views: joins with `alternatives` (`ViewJoin.Alternatives`) and the `pseudonym` operation (`ViewOperator.Pseudonym`,
  `ViewValue.Prefix`); the views `ledger` and `ledger_pseudonymized`.

### Fixed
- A split audit file whose parts are complete audit files (each with its own root element, header and company) is read
  as one, instead of failing with XAF-X001: the header and company come from the first part, repeated master data is
  merged by key, every part adds its own transactions, and each part is validated and checked against its own counts
  and totals. A later part with another root element gives XAF-V005.
