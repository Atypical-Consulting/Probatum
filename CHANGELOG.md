# Changelog

## [1.6.0](https://github.com/Atypical-Consulting/Probatum/compare/v1.5.0...v1.6.0) (2026-12-23)


### Added

* **package:** write a page for the coverage of the contracts ([#26](https://github.com/Atypical-Consulting/Probatum/issues/26)) ([6a6f8fe](https://github.com/Atypical-Consulting/Probatum/commit/6a6f8fe1b6c03a793d7c1ea71ed4f32b5d8de67f))
* **plugin:** add a skill that completes the contracts ([6a6f8fe](https://github.com/Atypical-Consulting/Probatum/commit/6a6f8fe1b6c03a793d7c1ea71ed4f32b5d8de67f)), closes [#16](https://github.com/Atypical-Consulting/Probatum/issues/16) [#17](https://github.com/Atypical-Consulting/Probatum/issues/17)
* **verifier:** read MaybeNull, MaybeNullWhen and AllowNull ([#36](https://github.com/Atypical-Consulting/Probatum/issues/36)) ([#38](https://github.com/Atypical-Consulting/Probatum/issues/38)) ([b6b57d2](https://github.com/Atypical-Consulting/Probatum/commit/b6b57d2503fe3ff4e028935456b55e78a9c03d1d))
* **verifier:** support the union types of C# 15 in verified code ([#6](https://github.com/Atypical-Consulting/Probatum/issues/6)) ([#28](https://github.com/Atypical-Consulting/Probatum/issues/28)) ([0efb0c1](https://github.com/Atypical-Consulting/Probatum/commit/0efb0c18545e06cd8049c8b0aaca1927c65e1787))


### Fixed

* **verifier:** check the components of a tuple value against its element types ([#29](https://github.com/Atypical-Consulting/Probatum/issues/29)) ([#31](https://github.com/Atypical-Consulting/Probatum/issues/31)) ([f0590ed](https://github.com/Atypical-Consulting/Probatum/commit/f0590ed81f34b94d57b7f32abf5634139a0bf641))
* **verifier:** check the default value of a type parameter against its type ([#30](https://github.com/Atypical-Consulting/Probatum/issues/30)) ([#34](https://github.com/Atypical-Consulting/Probatum/issues/34)) ([78543a9](https://github.com/Atypical-Consulting/Probatum/commit/78543a90c88d636d6121fe4ecf5cc6db7147b298))
* **verifier:** inherit the interface contract in static and inherited implementations ([#39](https://github.com/Atypical-Consulting/Probatum/issues/39)) ([#46](https://github.com/Atypical-Consulting/Probatum/issues/46)) ([b73370d](https://github.com/Atypical-Consulting/Probatum/commit/b73370d681bf3b8046273f153f985a6c3e5ac0a6))
* **verifier:** refuse a nullable view of a generic type ([#43](https://github.com/Atypical-Consulting/Probatum/issues/43)) ([#50](https://github.com/Atypical-Consulting/Probatum/issues/50)) ([d77b1a5](https://github.com/Atypical-Consulting/Probatum/commit/d77b1a5381ff644b1e301f5649b393cb0104ef50))
* **verifier:** refuse the dereference of a type parameter that can be null ([#35](https://github.com/Atypical-Consulting/Probatum/issues/35)) ([#42](https://github.com/Atypical-Consulting/Probatum/issues/42)) ([0ff428b](https://github.com/Atypical-Consulting/Probatum/commit/0ff428b2dba0e9b8efdf77d158d211e62e655063))


### Documentation

* **handoff:** record the owner's agreement on inherited implementations ([1038f6d](https://github.com/Atypical-Consulting/Probatum/commit/1038f6dfcff5570cd6a539cd9d4b752794410987))
* **handoff:** record the owner's agreement on the encoding of a type parameter ([1a512d9](https://github.com/Atypical-Consulting/Probatum/commit/1a512d983880142d9c9667315766258bdbf923d1))
* **handoff:** record the owner's agreement on the flow attributes ([fed74eb](https://github.com/Atypical-Consulting/Probatum/commit/fed74eb4c75ae289d04fa2f4643750ca17e9d4ca))
* **handoff:** record the owner's agreement on type parameters ([bcb6441](https://github.com/Atypical-Consulting/Probatum/commit/bcb644158c4fa0475ad90366d2cb591d9d832171))
* **handoff:** record the user's agreement on the new spec rules ([04e9dda](https://github.com/Atypical-Consulting/Probatum/commit/04e9ddad81c617a960b8f92eba7208b7432df31d))

## [1.5.0](https://github.com/Atypical-Consulting/Probatum/compare/v1.4.0...v1.5.0) (2026-12-21)


### Added

* **verifier:** provide the contracts of Math and MathF ([2230228](https://github.com/Atypical-Consulting/Probatum/commit/2230228a492c27b76ed32aab1a4ffdb3e06f6ac2))
* **verifier:** report the code that no contract describes ([#19](https://github.com/Atypical-Consulting/Probatum/issues/19)) ([fb1d0da](https://github.com/Atypical-Consulting/Probatum/commit/fb1d0daa5f3cb6af6e19263a89a38bcb43a4a53b)), closes [#15](https://github.com/Atypical-Consulting/Probatum/issues/15)
* **verifier:** support iterators ([#20](https://github.com/Atypical-Consulting/Probatum/issues/20)) ([2230228](https://github.com/Atypical-Consulting/Probatum/commit/2230228a492c27b76ed32aab1a4ffdb3e06f6ac2))
* **verifier:** support Span&lt;T&gt; and ReadOnlySpan&lt;T&gt; ([#24](https://github.com/Atypical-Consulting/Probatum/issues/24)) ([903a424](https://github.com/Atypical-Consulting/Probatum/commit/903a424520e96abe307a3ba6291c91007adab016))
* **verifier:** support the comparison of tuple variables and the conversions of ??, foreach and deconstructions ([2230228](https://github.com/Atypical-Consulting/Probatum/commit/2230228a492c27b76ed32aab1a4ffdb3e06f6ac2))


### Fixed

* **verifier:** give the guards their debug information ([#25](https://github.com/Atypical-Consulting/Probatum/issues/25)) ([e775735](https://github.com/Atypical-Consulting/Probatum/commit/e77573539983c4e9878ccb373d84f00af58f4671)), closes [#21](https://github.com/Atypical-Consulting/Probatum/issues/21)
* **verifier:** use the operator of each component in the comparison of two tuples ([2230228](https://github.com/Atypical-Consulting/Probatum/commit/2230228a492c27b76ed32aab1a4ffdb3e06f6ac2))

## [1.4.0](https://github.com/Atypical-Consulting/Probatum/compare/v1.3.0...v1.4.0) (2026-12-21)


### Added

* **editor:** attach the language server to the releases ([#5](https://github.com/Atypical-Consulting/Probatum/issues/5)) ([7ab7d96](https://github.com/Atypical-Consulting/Probatum/commit/7ab7d968c0f7b3a194a2db6675ce0ab403985abf))


### Fixed

* **compiler:** let the semantic model query the contracts ([7ab7d96](https://github.com/Atypical-Consulting/Probatum/commit/7ab7d968c0f7b3a194a2db6675ce0ab403985abf))
* **verifier:** forget the variable of a pattern that does not match ([8bd6fb0](https://github.com/Atypical-Consulting/Probatum/commit/8bd6fb004d5f7ee53be16805eddd8934440df406))
* **verifier:** support ?. before a call, GetValueOrDefault and the constant patterns of nullable values ([8bd6fb0](https://github.com/Atypical-Consulting/Probatum/commit/8bd6fb004d5f7ee53be16805eddd8934440df406))
* **verifier:** verify the body of the nested loops ([#18](https://github.com/Atypical-Consulting/Probatum/issues/18)) ([8bd6fb0](https://github.com/Atypical-Consulting/Probatum/commit/8bd6fb004d5f7ee53be16805eddd8934440df406))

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

* **verifier:** support the type decimal ([95053ce](https://github.com/Atypical-Consulting/Probatum/commit/95053ce696094287fca51bfb4c5f01b0a8175c2e))


### Fixed

* **verifier:** check the numbers of a ghost value against its declared type ([7a0a6a5](https://github.com/Atypical-Consulting/Probatum/commit/7a0a6a50a6605696f138a983fe26d2043d94a8f2))
* **verifier:** let throws ensures rely on the class invariant ([dd334e0](https://github.com/Atypical-Consulting/Probatum/commit/dd334e05543dfb847968ecbf2b9c95225de0955e))


### Documentation

* **handoff:** record the release, the agent tooling and an open question ([5c2b1e7](https://github.com/Atypical-Consulting/Probatum/commit/5c2b1e720c3a80627114103ac235d90134a6036f))

## [1.1.0](https://github.com/Atypical-Consulting/Probatum/compare/v1.0.0...v1.1.0) (2026-12-21)


### Added

* **plugin:** add a Claude Code plugin with Probatum skills ([df03164](https://github.com/Atypical-Consulting/Probatum/commit/df03164335de4eceebc3d59b1292263d2a221ddd))
* **website:** complete the social and search metadata ([1264b09](https://github.com/Atypical-Consulting/Probatum/commit/1264b09388ed8fd03f444927d38701e658d84614))
* **website:** give the landing a top bar and stronger visuals ([01918c7](https://github.com/Atypical-Consulting/Probatum/commit/01918c7bda3887607545dfa9ba0bbaa0d9f45892))
* **website:** publish llms.txt and a guide for AI agents ([b11dc90](https://github.com/Atypical-Consulting/Probatum/commit/b11dc908326c5e14f81d36543359dc3bf49628de))


### Fixed

* **verifier:** stop crashing on a pure call in a class invariant ([c2ebfce](https://github.com/Atypical-Consulting/Probatum/commit/c2ebfce6a151f9417ede30804e0293f8829508b6))


### Documentation

* **spec:** document the property pattern after 'is T' in a clause ([a8053d9](https://github.com/Atypical-Consulting/Probatum/commit/a8053d96e357de7be597087ae2514c32ac53d51d))
* **website:** add a tutorial in eight lessons ([8fb29eb](https://github.com/Atypical-Consulting/Probatum/commit/8fb29eb44da4a80065b40e4c3cca73f68cbbd1b8))
* **website:** say that the package is on nuget.org ([8d448d2](https://github.com/Atypical-Consulting/Probatum/commit/8d448d2185a1a6ee1851d28132dd7df7cfad5848))

## 1.0.0 (2026-12-21)


### Added

* **binder:** bind the contracts and report the errors that need no proof ([4b2ac73](https://github.com/Atypical-Consulting/Probatum/commit/4b2ac73a115eb50c9ee1748200e8b923dc321b43))
* **build:** enable the proofs of a project with VerifyContracts ([0186da2](https://github.com/Atypical-Consulting/Probatum/commit/0186da26cd88184f3877c4fcacf10d7cef84099f))
* **emit:** erase the ghost code, emit the guards and export the contracts ([da05325](https://github.com/Atypical-Consulting/Probatum/commit/da05325f69944a2ae531ff407df0d19668de9f5b))
* **package:** publish the compiler with the verifier as the NuGet package Probatum ([146f706](https://github.com/Atypical-Consulting/Probatum/commit/146f70661ed04028af3f23aa95c6ff9e8c83d74a))
* **prelude:** add the mathematical types and the contracts of the base library ([ab33b22](https://github.com/Atypical-Consulting/Probatum/commit/ab33b22f7b4ed5e0efd6982d425788756590faa2))
* **syntax:** parse contracts behind the contracts feature ([e99c122](https://github.com/Atypical-Consulting/Probatum/commit/e99c122903b5656b1fb4ccfd33cd826f14f6cc67))
* **verifier:** add the intermediate language, the VC generator and the solver driver ([dbce27d](https://github.com/Atypical-Consulting/Probatum/commit/dbce27d1eec2136a4ee9059cecbfd6dbede24c68))
* **verifier:** prove the members with the solver ([8392276](https://github.com/Atypical-Consulting/Probatum/commit/83922763a37201ae9e08fe33af94543d29330ef1))


### Fixed

* **operations:** do not fail when an analyzer asks for the operations of a contract ([2e08cbc](https://github.com/Atypical-Consulting/Probatum/commit/2e08cbc0b3625be365bd57eab866b19e9fed91a4))
* **smt:** read the answers of the solver that have several lines ([0be409b](https://github.com/Atypical-Consulting/Probatum/commit/0be409bab73a2e544795fef01059c917fad55577))
* **verifier:** accept any unfinished program and name the labels deterministically ([7bf67be](https://github.com/Atypical-Consulting/Probatum/commit/7bf67be8f3161b63fb43f20c2134f2abc5320c9c))
* **verifier:** close the soundness holes found by adversarial programs ([57d7457](https://github.com/Atypical-Consulting/Probatum/commit/57d745777fe428cc1295fc4a29e35ceedbdd8563))
* **verifier:** follow a thrown exception with the type of the object that is created ([7199dc1](https://github.com/Atypical-Consulting/Probatum/commit/7199dc15daa0575e71868141ffe393ab2300cc8b))
* **verifier:** name the closed type in FV0036 ([fb4b6ae](https://github.com/Atypical-Consulting/Probatum/commit/fb4b6ae463dd8d3b563ad3bd6e7a81381bd7a5ca))
* **verifier:** never translate an expression that contains errors ([6c4d005](https://github.com/Atypical-Consulting/Probatum/commit/6c4d00509fc5bd499d01c1cce12176e3274ab8b8))


### Performance

* **binder:** do not bind the calls twice when no ghost method has their name ([4f8008b](https://github.com/Atypical-Consulting/Probatum/commit/4f8008b26b91aec5130a39cde7bb801130dd0424))


### Changed

* **release:** pin the first release with a commit footer, not with the configuration ([10792fe](https://github.com/Atypical-Consulting/Probatum/commit/10792fe0e7b727bf3f7a1e589fe872b312a9b651))
* **verifier:** remove the solver seed flag, which nothing reads ([fa74a99](https://github.com/Atypical-Consulting/Probatum/commit/fa74a99e8af06eff92a0f505d33b1e8049e9343d))


### Documentation

* add the community files and the banner of the project ([389d69a](https://github.com/Atypical-Consulting/Probatum/commit/389d69a91ee73b5a491e5f685245eca9662c4cd6))
* **contracts:** add the language spec, the handoff and the acceptance suite ([4f76386](https://github.com/Atypical-Consulting/Probatum/commit/4f76386467d09b414428926330ea16ad8376e704))
* **contracts:** record the approval of the decisions ([8002e9d](https://github.com/Atypical-Consulting/Probatum/commit/8002e9d41d5c1c9d672aedbbceaa97c62123ae07))
* **contracts:** record the package, the website and the CI on GitHub in the handoff ([cd5e3bc](https://github.com/Atypical-Consulting/Probatum/commit/cd5e3bc66df881a50db6790049bb5ba927f1c3b5))
* **contracts:** record the platforms that were tested ([8f71999](https://github.com/Atypical-Consulting/Probatum/commit/8f719992e7132ef012c0c6355746034c9b87412e))
* **contracts:** record the progress, the decisions and the limits of v1 ([4a10db8](https://github.com/Atypical-Consulting/Probatum/commit/4a10db8b7286b25099488715f23035e6f978dd3f))
* **handoff:** record the platforms of the CI and the analyzers ([12341c7](https://github.com/Atypical-Consulting/Probatum/commit/12341c77a3aea398b3350abb93a1212d372db2d9))
* **handoff:** the CI runs the whole harness on Linux x64, Windows and macOS ([9ab3898](https://github.com/Atypical-Consulting/Probatum/commit/9ab38981ad78730b33eec7073b966cc139192786))
* present the package, the releases and the weekly merge with Roslyn ([c346ed0](https://github.com/Atypical-Consulting/Probatum/commit/c346ed05ea392c7e0c68908f3a72532f507622eb))
* **spec:** list every member of the prelude ([e0902cb](https://github.com/Atypical-Consulting/Probatum/commit/e0902cb14db927f12276423517cc4955f070ea76))
* **spec:** name the one solver that the compiler accepts ([1a1b634](https://github.com/Atypical-Consulting/Probatum/commit/1a1b63425b76bd1d8dcd79b5afad9e1b33077bd5))
* **spec:** state that the warnings of C# do not read the contracts ([3593e44](https://github.com/Atypical-Consulting/Probatum/commit/3593e44bb59fbd43b0d761d104a84ed18c288c79))
* **website:** add the site, with a landing page drawn as a patent sheet ([4f67ab6](https://github.com/Atypical-Consulting/Probatum/commit/4f67ab60e69c9bea080391e8b5f3f3d9a80eb486))
* **website:** use the current version of actions/cache ([3e33ee4](https://github.com/Atypical-Consulting/Probatum/commit/3e33ee4f257c03ce0bd5a77a81f0ef05266f11ad))
* **website:** write the English documentation ([8a3cce9](https://github.com/Atypical-Consulting/Probatum/commit/8a3cce96e9cccc7728e9c978eda7cff89159c531))

## Changelog

All notable changes to Probatum are documented in this file. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the package follows [Semantic Versioning](https://semver.org).
The weekly merges with [Roslyn](https://github.com/dotnet/roslyn) are listed under Dependencies.
