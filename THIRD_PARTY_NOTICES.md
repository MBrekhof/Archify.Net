# Third-party notices

Archify.Net's own license is in [`LICENSE`](LICENSE) (Apache-2.0); [`NOTICE`](NOTICE) carries its attribution and the
notice of Archify, and [`LICENSE-MIT`](LICENSE-MIT) preserves the MIT notice of the versions that follow Archify v3.2.0
or earlier. The notices below cover code from other projects: first the ones specific to the port, then Archify's own
third-party notices, unchanged.

## Pele (the C# port)

Pele (https://github.com/obsidianmd/pele) is the chart renderer that Archify vendors, at version 1.3.0. Its license
text is in Archify's notices below. In Archify.Net that notice covers:

- the C# port of Pele 1.3.0 in `src/Archify.Net.Core/Pele/`;
- `tools/pele-internals/pele-internals.mjs`, a bundle of Pele 1.3.0 source that the fixture capture uses;
- the seed inputs under `tools/chart-seeds/` taken from Pele's `tests/corpus`, `tests/compat` and `tests/render`, and
  Pele's `random` and `mutator` (`tests/support/corpus.ts`), copied into `tools/capture-fixtures.mjs`.

Pele's zoom controls, and the Lucide icon its license also names, are not ported.

```
MIT License

Copyright (c) 2026 kepano

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## V8 and fdlibm

`src/Archify.Net.Core/Js/JsMath.cs` ports V8 13.6.233.17's `src/base/ieee754.cc`, which is adapted from Sun's fdlibm.
The file's header keeps the Sun Microsystems notice and the V8 BSD-style notice.

## CodeQL line fingerprints and the SARIF schema (Code Analysis)

`src/Archify.Net.CodeAnalysis/External/LineFingerprints.cs` is the C# port of a line hash adapted from
https://github.com/github/codeql-action (`src/fingerprints.ts`, revision `592d162b`), Copyright (c) 2020 GitHub, under the
MIT License; the permission notice printed in full under Pele above applies to it word for word. The same project embeds
the unmodified OASIS SARIF 2.1.0 schema, described in Archify's notices below under "Code Analysis external diagnostics".
Both license files are in `upstream/modules/code-analysis/import/vendor/` in the repository.

## three.js (Code Analysis Atlas 3D)

`Archify.Net.CodeAnalysis` embeds the unmodified minified build of three.js r128 and writes it into analysis pages that have
an architecture diagram. It is described in Archify's notices below under "Code Analysis Atlas 3D". Copyright 2010-2021
three.js authors, under the MIT License; the permission notice printed in full under Pele above applies to it word for word.
The license file is `upstream/modules/code-analysis/overlay/vendor/THREE-LICENSE.txt` in the repository.

## Archify's third-party notices

The text below is Archify v3.5.0's `THIRD_PARTY_NOTICES.md`, unchanged. Its section on the shared HTML parser describes a
component that Archify.Net does not include.

--------------------------------------------------------------------------------

# Third-party notices

Archify includes optional vector data for third-party brand marks. These marks
are provided only to identify technologies and services in user-authored
diagrams. Their inclusion does not imply sponsorship, endorsement, partnership,
or affiliation with Archify.

Archify's license and historical MIT grants are described in LICENSE, NOTICE,
and LICENSE-MIT. The software license does not
replace the copyright licenses, trademark policies, or brand guidelines that
apply to third-party marks. Users are responsible for confirming that their
particular use is permitted.

## Simple Icons

Most of the built-in vector paths and their metadata were generated from
[Simple Icons 16.28.0](https://github.com/simple-icons/simple-icons/tree/16.28.0).
Simple Icons makes its collection work available under
[CC0 1.0 Universal](https://github.com/simple-icons/simple-icons/blob/16.28.0/LICENSE.md).

As Simple Icons explains in its
[disclaimer](https://github.com/simple-icons/simple-icons/blob/16.28.0/DISCLAIMER.md),
CC0 for the collection does not mean that every underlying icon is CC0. License
and brand-guideline metadata may be incomplete or change over time. The absence
of an individual license entry is not a grant of permission.

Archify embeds the selected icons as vector-path data and may render them in a
user-selected color. The following individual licenses were recorded in the
pinned Simple Icons 16.28.0 metadata:

| Mark | Recorded source | Recorded license | Archify treatment |
|---|---|---|---|
| Angular | [Angular press kit](https://angular.dev/press-kit) | [`CC-BY-4.0`](https://creativecommons.org/licenses/by/4.0/) | Embedded as vector-path data; color may be changed by the authored diagram. |
| Apache Airflow | [Apache logos](https://apache.org/logos) | [`Apache-2.0`](https://www.apache.org/licenses/LICENSE-2.0) | Embedded as vector-path data; Apache trademarks remain subject to the [ASF trademark policy](https://www.apache.org/foundation/marks/). |
| Apache Kafka | [Apache logos](https://apache.org/logos) | [`Apache-2.0`](https://www.apache.org/licenses/LICENSE-2.0) | Embedded as vector-path data; Apache trademarks remain subject to the [ASF trademark policy](https://www.apache.org/foundation/marks/). |
| .NET | [.NET brand repository](https://github.com/dotnet/brand/blob/c7d0f51b8ec59531332d05fb27a5b758a7a3d689/logo/dotnet-logo.svg) | [`CC0-1.0`](https://creativecommons.org/publicdomain/zero/1.0/) | Embedded as vector-path data; color may be changed by the authored diagram. |
| JavaScript | [JS community logo](https://github.com/voodootikigod/logo.js/blob/1544bdeed6d618a6cfe4f0650d04ab8d9cfa76d9/js.svg) | [`MIT`](https://github.com/voodootikigod/logo.js/blob/1544bdeed6d618a6cfe4f0650d04ab8d9cfa76d9/LICENSE) | Embedded as vector-path data; color may be changed by the authored diagram. |
| Jenkins | [Jenkins artwork source](https://get.jenkins.io/art/) | [`CC-BY-SA-3.0`](https://creativecommons.org/licenses/by-sa/3.0/) | Embedded as vector-path data; color may be changed by the authored diagram. Jenkins retains its trademark rights. |
| Rust | [Rust project](https://www.rust-lang.org) | [`CC-BY-SA-4.0`](https://creativecommons.org/licenses/by-sa/4.0/) | Embedded as vector-path data; color may be changed by the authored diagram. See the [Rust media guide](https://www.rust-lang.org/policies/media-guide). |
| Vue.js | [Vue logo source](https://github.com/vuejs/art/blob/a1c78b74569b70a25300925b4eacfefcc143b8f6/logo.svg) | [`CC-BY-NC-SA-4.0`](https://creativecommons.org/licenses/by-nc-sa/4.0/) | Embedded as vector-path data; color may be changed by the authored diagram. The non-commercial and share-alike conditions remain applicable; see the [Vue artwork terms](https://github.com/vuejs/art/blob/a1c78b74569b70a25300925b4eacfefcc143b8f6/README.md). |

The source, guideline, and known license fields for every packaged mark are
preserved in `renderers/shared/generated-brand-marks.mjs`.

## OpenAI mark

The OpenAI vector path is recorded from the
[OpenAI brand guidelines](https://openai.com/brand/), not from Simple Icons.
Use remains subject to those current guidelines and any applicable trademark
rights. Its inclusion does not state or imply endorsement by OpenAI.

## JetBrains Mono

Delivered Archify viewer artifacts embed the JetBrains Mono variable font
subsets served by Google Fonts. For characters covered by these subsets, font
selection does not depend on a network request or a locally installed copy.
Uncovered characters (including CJK) still use the system fallback stack;
browser and operating-system rasterization can differ.
JetBrains Mono is maintained at
[github.com/JetBrains/JetBrainsMono](https://github.com/JetBrains/JetBrainsMono)
and is distributed under the SIL Open Font License 1.1. The complete license
text is preserved in `assets/JetBrainsMono-OFL.txt` in the packaged Skill and
in the font CSS carried by standalone HTML and SVG exports.

## Excalifont

Delivered Archify viewer artifacts also embed the Excalifont Regular WOFF2 font
for the hand-drawn visual presets (`sketch`, `pastel`, `playbook`, and
`notebook`). For characters covered by Excalifont, rendering does not depend on
a network request or locally installed font; uncovered characters (including
CJK) fall back to the local handwriting/system font stack. Excalifont is
maintained at [github.com/excalidraw/excalifont](https://github.com/excalidraw/excalifont)
by Excalidraw and distributed under the SIL Open Font License 1.1, whose
complete text is preserved in `assets/JetBrainsMono-OFL.txt` and in the
embedded font CSS carried by standalone HTML and SVG exports.

## Pele

The explainer renders Mermaid chart fences with an unmodified subset of
[Pele 1.3.0](https://github.com/obsidianmd/pele), copyright (c) 2026 kepano,
distributed under the MIT License. The subset and its license text are in
`explainer/vendor/pele/` in the packaged Skill. Charts are rendered to static
SVG when a page is built; delivered pages contain no Pele code.

## No additional rights granted

Brand names, logos, and trademarks remain the property of their respective
owners. This notice records provenance and known terms; it does not grant rights
that Archify does not hold, and it does not state that every packaged mark has
been cleared for every commercial, promotional, or redistributive use.

## Shared HTML parser

Archify uses parse5 7.3.0 (MIT) and entities
6.0.1 (BSD-2-Clause), bundled into `shared/vendor/html-parser.mjs`. The parser is
not embedded in generated HTML. Pinned sources, rebuild instructions and the
complete licenses are in `shared/vendor/`.

## Code Analysis external diagnostics

The Code Analysis module includes the unmodified
[OASIS SARIF 2.1.0 schema](https://github.com/oasis-tcs/sarif-spec/blob/1742a253eb654bf8a4ed7c60eaef7412b2c23553/sarif-2.1/schema/sarif-schema-2.1.0.json)
from revision `1742a253`. Its repository content is governed by the
[OASIS license terms and policies](https://github.com/oasis-tcs/sarif-spec/blob/1742a253eb654bf8a4ed7c60eaef7412b2c23553/LICENSE.md),
including RF on RAND Terms Mode. The original terms are preserved in
`modules/code-analysis/import/vendor/OASIS-LICENSE.md` in the packaged Skill.

The line-context fingerprint algorithm is adapted from
[github/codeql-action](https://github.com/github/codeql-action/blob/592d162ba3b2f5a3411d2cbf01df9f82c492f269/src/fingerprints.ts),
revision `592d162b`, copyright (c) 2020 GitHub, under the MIT License.
The complete license is preserved in
`modules/code-analysis/import/vendor/CODEQL-LICENSE.txt` in the packaged Skill.

## Code Analysis Atlas 3D

The Atlas 3D view includes the unmodified minified build of
[three.js](https://github.com/mrdoob/three.js) r128 (`three@0.128.0` on npm,
`build/three.min.js`), copyright 2010-2021 three.js authors, under the MIT
License. It is embedded in the analysis page and runs only when Atlas 3D is
opened. The complete license is preserved in
`modules/code-analysis/overlay/vendor/THREE-LICENSE.txt` in the packaged Skill.
