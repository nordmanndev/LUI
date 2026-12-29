# The repository: the packages, the projects and the line of .NET (RepositoryLayoutTests, LtsLineTests, and the refusals of the build).
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# A package version sneaks into a project file. Central package management refuses it at restore time (NU1008)
# — the toolchain is the guard; the test No_PackageReference_carries_a_Version is the second line, for a tree
# that turns central management off.
expect_refused "package-version-in-csproj" "${ARCHITECTURE_PROJECT}" NU1008 \
  "central package management: a version belongs in Directory.Packages.props" \
  "sed -i 's|<PackageReference Include=\"symspell\" />|<PackageReference Include=\"symspell\" Version=\"6.7.3\" />|' src/Nordmann.LUI/Nordmann.LUI.csproj"

# A package without a central version. Central package management refuses
# this at restore time (NU1010) — the toolchain is the guard here, the test
# Every_PackageReference_has_a_Central_PackageVersion is the second line.
expect_refused "package-without-central-version" "${ARCHITECTURE_PROJECT}" NU1010 \
  "central package management: every package has a central version" \
  "sed -i 's|<PackageReference Include=\"NetArchTest.Rules\" />|<PackageReference Include=\"NetArchTest.Rules\" /><PackageReference Include=\"Serilog\" />|' ${ARCHITECTURE_PROJECT}"

# The sample becomes packable.
expect_caught "sample-is-packable" "${ARCHITECTURE_PROJECT}" \
  "Only_the_library_project_is_packable" \
  "sed -i 's|<IsPackable>false</IsPackable>|<IsPackable>true</IsPackable>|' samples/Lui.Sample/Lui.Sample.csproj"

# The library reaches for another project. The stub has no reference back,
# so the build stays valid and the test has to be the one that reacts.
expect_caught "library-references-another-project" "${ARCHITECTURE_PROJECT}" \
  "The_library_project_references_no_other_project" \
  "mkdir -p tests/Stub && printf '<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>' > tests/Stub/Stub.csproj && sed -i 's|</Project>|  <ItemGroup><ProjectReference Include=\"../../tests/Stub/Stub.csproj\" /></ItemGroup></Project>|' src/Nordmann.LUI/Nordmann.LUI.csproj"

# An undocumented dependency — with its central version, so the build
# stays valid and the *test* has to be the one that reacts.
expect_caught "undocumented-dependency" "${ARCHITECTURE_PROJECT}" \
  "The_library_references_only_the_documented_dependencies" \
  "sed -i 's|<PackageReference Include=\"symspell\" />|<PackageReference Include=\"symspell\" /><PackageReference Include=\"Serilog\" />|' src/Nordmann.LUI/Nordmann.LUI.csproj && sed -i 's|<PackageVersion Include=\"symspell\" Version=\"6.7.3\" />|<PackageVersion Include=\"symspell\" Version=\"6.7.3\" /><PackageVersion Include=\"Serilog\" Version=\"4.3.1\" />|' Directory.Packages.props"

# The licence or the readme of the package changes.
expect_caught "package-readme-missing" "${ARCHITECTURE_PROJECT}" \
  "The_library_ships_the_readme_and_the_mit_license" \
  "sed -i 's|<PackageReadmeFile>README.md</PackageReadmeFile>|<PackageReadmeFile>Handbook.md</PackageReadmeFile>|' src/Nordmann.LUI/Nordmann.LUI.csproj"

# The core takes a dependency of the hosting (ADR-0018): the console application would carry it.
expect_caught "core-references-the-hosting-abstractions" "${ARCHITECTURE_PROJECT}" \
  "The_library_ships_only_the_documented_runtime_dependencies" \
  "sed -i 's|<PackageReference Include=\"symspell\" />|<PackageReference Include=\"symspell\" /><PackageReference Include=\"Microsoft.Extensions.DependencyInjection.Abstractions\" />|' src/Nordmann.LUI/Nordmann.LUI.csproj"

# A pinned version nobody references (ADR-0019) — the pin that Alba was.
expect_caught "unused-central-package-version" "${ARCHITECTURE_PROJECT}" \
  "Every_Central_PackageVersion_is_referenced_somewhere" \
  "sed -i 's|<PackageVersion Include=\"symspell\" Version=\"6.7.3\" />|<PackageVersion Include=\"symspell\" Version=\"6.7.3\" /><PackageVersion Include=\"Alba\" Version=\"8.5.3\" />|' Directory.Packages.props"

# Dependabot may propose the next major of the line of .NET again (issue #223, ADR-0047): the packages of 11.0 bring another
# SQLite engine.
expect_caught "dependabot-proposes-a-new-major-of-microsoft" "${ARCHITECTURE_PROJECT}" \
  "Dependabot_proposes_no_new_major_of_the_line_of_dotnet" \
  "sed -i \"s|- dependency-name: 'Microsoft.Data.Sqlite\\*'|- dependency-name: 'Microsoft.Data.Sqlite'|\" .github/dependabot.yml"

# Dependabot may propose the next band of the SDK (issue #223, ADR-0047): global.json and the CI name the band of 10.0.4xx.
expect_caught "dependabot-proposes-a-new-band-of-the-sdk" "${ARCHITECTURE_PROJECT}" \
  "Dependabot_proposes_no_new_band_of_the_sdk" \
  "sed -i \"s|versions: \\['>= 10.0.500'\\]|versions: ['>= 11.0.100']|\" .github/dependabot.yml"

# Dependabot moves the runtime family in parts again (issue #415, ADR-0047): the family has one version, so no part can be green.
expect_caught "dependabot-moves-the-runtime-family-in-parts" "${ARCHITECTURE_PROJECT}" \
  "Dependabot_moves_the_runtime_family_in_one_pull_request" \
  "sed -i \"/^          - 'System.IO.Hashing'\$/d\" .github/dependabot.yml"
