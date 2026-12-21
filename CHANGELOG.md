# Changelog

## [1.3.0](https://github.com/Atypical-Consulting/Probatum/compare/v1.2.0...v1.3.0) (2026-12-21)


### Added

* **verifier:** support async and await ([#12](https://github.com/Atypical-Consulting/Probatum/issues/12)) ([5bc4b02](https://github.com/Atypical-Consulting/Probatum/commit/5bc4b02240331982ec4d6ea99a8e7b143caf9cca))
* **verifier:** support double and float ([#13](https://github.com/Atypical-Consulting/Probatum/issues/13)) ([bc6428e](https://github.com/Atypical-Consulting/Probatum/commit/bc6428e220b4d32d3edd73979a019b4caa277b21))
* **verifier:** support the interpolated strings ([#7](https://github.com/Atypical-Consulting/Probatum/issues/7)) ([7849b15](https://github.com/Atypical-Consulting/Probatum/commit/7849b15f2de12d3c54c3cca633ed855b23462a0b))
* **verifier:** support the local functions ([#10](https://github.com/Atypical-Consulting/Probatum/issues/10)) ([98ceb8c](https://github.com/Atypical-Consulting/Probatum/commit/98ceb8c98dfa388d877051a54bdcf9478293dde2))
* **verifier:** support the operators of the nullable value types ([#8](https://github.com/Atypical-Consulting/Probatum/issues/8)) ([94b1684](https://github.com/Atypical-Consulting/Probatum/commit/94b168431c6d542013d27b6c2c6055e8f9f16e9d))
* **verifier:** support the remainder and the conversions of decimal ([#9](https://github.com/Atypical-Consulting/Probatum/issues/9)) ([b97e8da](https://github.com/Atypical-Consulting/Probatum/commit/b97e8daea1a5181f9bf85a9aaee81d68c8f8a99f))


### Fixed

* **verifier:** check the range of the conversions from and to nullable values ([94b1684](https://github.com/Atypical-Consulting/Probatum/commit/94b168431c6d542013d27b6c2c6055e8f9f16e9d))
* **verifier:** convert the components of the tuples ([bc6428e](https://github.com/Atypical-Consulting/Probatum/commit/bc6428e220b4d32d3edd73979a019b4caa277b21))
* **verifier:** negate the patterns with `not` once ([bc6428e](https://github.com/Atypical-Consulting/Probatum/commit/bc6428e220b4d32d3edd73979a019b4caa277b21))
* **verifier:** support the loops and the switches of finally and catch blocks ([98ceb8c](https://github.com/Atypical-Consulting/Probatum/commit/98ceb8c98dfa388d877051a54bdcf9478293dde2))

## [1.2.0](https://github.com/Atypical-Consulting/Probatum/compare/v1.1.0...v1.2.0) (2026-12-21)


### Added

* **verifier:** support the type decimal ([d7607fa](https://github.com/Atypical-Consulting/Probatum/commit/d7607faacf9809942ac83432999f42157185acbd))


### Fixed

* **verifier:** check the numbers of a ghost value against its declared type ([3a63474](https://github.com/Atypical-Consulting/Probatum/commit/3a63474a0a5e54303390fd6ecc53e365654797cf))
* **verifier:** let throws ensures rely on the class invariant ([f607871](https://github.com/Atypical-Consulting/Probatum/commit/f607871c33e1e5e1552239bd1c6075c9c1bdb203))


### Documentation

* **handoff:** record the release, the agent tooling and an open question ([4ba8afa](https://github.com/Atypical-Consulting/Probatum/commit/4ba8afaf73afb929b7e885632e4ca3f1e9513672))

## [1.1.0](https://github.com/Atypical-Consulting/Probatum/compare/v1.0.0...v1.1.0) (2026-12-21)


### Added

* **plugin:** add a Claude Code plugin with Probatum skills ([c59c66f](https://github.com/Atypical-Consulting/Probatum/commit/c59c66f5d2b25d1e043d00e1acf3007f11cbe0a2))
* **website:** complete the social and search metadata ([f575d00](https://github.com/Atypical-Consulting/Probatum/commit/f575d002ef4dfdaa4f9a013ade289e27e37390ce))
* **website:** give the landing a top bar and stronger visuals ([2c2efb4](https://github.com/Atypical-Consulting/Probatum/commit/2c2efb4a983198edb0b34ba0673b824e64ba156f))
* **website:** publish llms.txt and a guide for AI agents ([b8d3fec](https://github.com/Atypical-Consulting/Probatum/commit/b8d3fec3c1048a1abd2f627944e039623419f950))


### Fixed

* **verifier:** stop crashing on a pure call in a class invariant ([1c7076c](https://github.com/Atypical-Consulting/Probatum/commit/1c7076c21dfa934209abdfb383fefda5fda321bc))


### Documentation

* **spec:** document the property pattern after 'is T' in a clause ([c83819a](https://github.com/Atypical-Consulting/Probatum/commit/c83819a7ef74fe0c8339ff391fe0a742b40a12b6))
* **website:** add a tutorial in eight lessons ([aa68e29](https://github.com/Atypical-Consulting/Probatum/commit/aa68e29ae36eb8e1c330f0184867a2cf651c431f))
* **website:** say that the package is on nuget.org ([82ac03c](https://github.com/Atypical-Consulting/Probatum/commit/82ac03ccc9bb71d00f3195997b5dd8497398f7f6))

## 1.0.0 (2026-12-21)


### Added

* **binder:** bind the contracts and report the errors that need no proof ([4b2ac73](https://github.com/Atypical-Consulting/Probatum/commit/4b2ac73a115eb50c9ee1748200e8b923dc321b43))
* **build:** enable the proofs of a project with VerifyContracts ([0186da2](https://github.com/Atypical-Consulting/Probatum/commit/0186da26cd88184f3877c4fcacf10d7cef84099f))
* **emit:** erase the ghost code, emit the guards and export the contracts ([da05325](https://github.com/Atypical-Consulting/Probatum/commit/da05325f69944a2ae531ff407df0d19668de9f5b))
* **package:** publish the compiler with the verifier as the NuGet package Probatum ([4c89a5c](https://github.com/Atypical-Consulting/Probatum/commit/4c89a5c9759466c395670873790e789fbad6f2a6))
* **prelude:** add the mathematical types and the contracts of the base library ([ab33b22](https://github.com/Atypical-Consulting/Probatum/commit/ab33b22f7b4ed5e0efd6982d425788756590faa2))
* **syntax:** parse contracts behind the contracts feature ([e99c122](https://github.com/Atypical-Consulting/Probatum/commit/e99c122903b5656b1fb4ccfd33cd826f14f6cc67))
* **verifier:** add the intermediate language, the VC generator and the solver driver ([dbce27d](https://github.com/Atypical-Consulting/Probatum/commit/dbce27d1eec2136a4ee9059cecbfd6dbede24c68))
* **verifier:** prove the members with the solver ([8392276](https://github.com/Atypical-Consulting/Probatum/commit/83922763a37201ae9e08fe33af94543d29330ef1))


### Fixed

* **operations:** do not fail when an analyzer asks for the operations of a contract ([49b5d0b](https://github.com/Atypical-Consulting/Probatum/commit/49b5d0ba603f2d74d322e9f7c733e95d3c8a526c))
* **smt:** read the answers of the solver that have several lines ([0be409b](https://github.com/Atypical-Consulting/Probatum/commit/0be409bab73a2e544795fef01059c917fad55577))
* **verifier:** accept any unfinished program and name the labels deterministically ([7bf67be](https://github.com/Atypical-Consulting/Probatum/commit/7bf67be8f3161b63fb43f20c2134f2abc5320c9c))
* **verifier:** close the soundness holes found by adversarial programs ([57d7457](https://github.com/Atypical-Consulting/Probatum/commit/57d745777fe428cc1295fc4a29e35ceedbdd8563))
* **verifier:** follow a thrown exception with the type of the object that is created ([6a76e1d](https://github.com/Atypical-Consulting/Probatum/commit/6a76e1da392579c0054144ace6949880ac2a0d96))
* **verifier:** name the closed type in FV0036 ([7ba53a2](https://github.com/Atypical-Consulting/Probatum/commit/7ba53a2ec1c53e57e0ae59c043f9a8c5e1ef6d4c))
* **verifier:** never translate an expression that contains errors ([6c4d005](https://github.com/Atypical-Consulting/Probatum/commit/6c4d00509fc5bd499d01c1cce12176e3274ab8b8))


### Performance

* **binder:** do not bind the calls twice when no ghost method has their name ([4f8008b](https://github.com/Atypical-Consulting/Probatum/commit/4f8008b26b91aec5130a39cde7bb801130dd0424))


### Changed

* **release:** pin the first release with a commit footer, not with the configuration ([110924c](https://github.com/Atypical-Consulting/Probatum/commit/110924c3e46d5bb8ed5103f53d558a83d320e530))
* **verifier:** remove the solver seed flag, which nothing reads ([9f8ad51](https://github.com/Atypical-Consulting/Probatum/commit/9f8ad516e61447590db113e7c3bddfd8a21eb7f6))


### Documentation

* add the community files and the banner of the project ([389d69a](https://github.com/Atypical-Consulting/Probatum/commit/389d69a91ee73b5a491e5f685245eca9662c4cd6))
* **contracts:** add the language spec, the handoff and the acceptance suite ([4f76386](https://github.com/Atypical-Consulting/Probatum/commit/4f76386467d09b414428926330ea16ad8376e704))
* **contracts:** record the approval of the decisions ([8002e9d](https://github.com/Atypical-Consulting/Probatum/commit/8002e9d41d5c1c9d672aedbbceaa97c62123ae07))
* **contracts:** record the package, the website and the CI on GitHub in the handoff ([1cf3894](https://github.com/Atypical-Consulting/Probatum/commit/1cf3894cd5fa06877ab7560ed04e70befeb2543d))
* **contracts:** record the platforms that were tested ([8f71999](https://github.com/Atypical-Consulting/Probatum/commit/8f719992e7132ef012c0c6355746034c9b87412e))
* **contracts:** record the progress, the decisions and the limits of v1 ([4a10db8](https://github.com/Atypical-Consulting/Probatum/commit/4a10db8b7286b25099488715f23035e6f978dd3f))
* **handoff:** record the platforms of the CI and the analyzers ([2a00178](https://github.com/Atypical-Consulting/Probatum/commit/2a00178cb3a015cf7a901877cf7d13189936d7aa))
* **handoff:** the CI runs the whole harness on Linux x64, Windows and macOS ([e474aab](https://github.com/Atypical-Consulting/Probatum/commit/e474aab9a47a26182810c0fe07de8127d210fd59))
* present the package, the releases and the weekly merge with Roslyn ([f2026b4](https://github.com/Atypical-Consulting/Probatum/commit/f2026b44d854ac23ed81074da2a3e5a9d97467ab))
* **spec:** list every member of the prelude ([3124787](https://github.com/Atypical-Consulting/Probatum/commit/31247874a34c10368a982d9558cdb3e49e02795f))
* **spec:** name the one solver that the compiler accepts ([056bdde](https://github.com/Atypical-Consulting/Probatum/commit/056bdde6852bdf4693731911ffb2b17f21089f22))
* **spec:** state that the warnings of C# do not read the contracts ([60371af](https://github.com/Atypical-Consulting/Probatum/commit/60371af86075c52a23f4870146b61943a07983ac))
* **website:** add the site, with a landing page drawn as a patent sheet ([206e113](https://github.com/Atypical-Consulting/Probatum/commit/206e11348e18e3b79e29930fe159da4213d0d7db))
* **website:** use the current version of actions/cache ([de18bd7](https://github.com/Atypical-Consulting/Probatum/commit/de18bd7ce65ed913851a8b9fffc624b8c211d28e))
* **website:** write the English documentation ([068b4b5](https://github.com/Atypical-Consulting/Probatum/commit/068b4b50a985e1693cf0411c52a07b4a655f8464))

## Changelog

All notable changes to Probatum are documented in this file. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the package follows [Semantic Versioning](https://semver.org).
The weekly merges with [Roslyn](https://github.com/dotnet/roslyn) are listed under Dependencies.
