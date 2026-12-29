# The search form of a text and the similarity measures (unit).
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# The German transliteration of ADR-0005 changes — "ä" becomes "a" instead of
# "ae" — and the unit layer is the one that has to notice.
expect_caught "the-transliteration-is-gone" "${UNIT_PROJECT}" \
  "FullyQualifiedName~NormalizerTests" \
  "sed -i \"s|\\['ä'\\] = \\\"ae\\\";|['ä'] = \\\"a\\\";|\" src/Nordmann.LUI/Normalization/Normalizer.cs"

# Two empty texts reach the division of the measure (issue #107): 0 / 0 is not a number, and a ranking that sorts by
# it has no order.
expect_caught "two-empty-texts-divided-by-zero" "${UNIT_PROJECT}" \
  "FullyQualifiedName~SimilarityTests" \
  "sed -i '0,/        if (first.SequenceEqual(second))/s//        if (first.SequenceEqual(second) \&\& first.Length > 0)/' src/Nordmann.LUI/Similarity/DamerauMeasure.cs"

# 26u'. The same for the other measure whose branch was removed (review of pull request 113, M1): the rule is one, the
# files are two.
expect_caught "two-empty-texts-divided-by-zero-levenshtein" "${UNIT_PROJECT}" \
  "FullyQualifiedName~SimilarityTests" \
  "sed -i '0,/        if (first.SequenceEqual(second))/s//        if (first.SequenceEqual(second) \&\& first.Length > 0)/' src/Nordmann.LUI/Similarity/LevenshteinMeasure.cs"

# An N-gram Dice that allocates (issue #325): the measure compares up to 500 candidates of a query on the stack. A buffer on the heap for
# every call is what the clean window refuses — 0 bytes, by the rule of the other three measures (ADR-0079).
expect_caught "ngram-dice-allocates-its-buffer" "${UNIT_PROJECT}" \
  "NgramDiceEquivalenceTests.A_comparison_allocates_nothing" \
  "sed -i 's|var buffer = stack;|Span<uint> buffer = new uint[stack.Length];|' src/Nordmann.LUI/LuiSimilarity.cs"

# A probe that does not name the iteration that allocated (issue #134): the report of a dirty
# window has to name the iteration and the amount. A report that says only "something
# allocated" sends the next one after the wrong thing — and the run of 43228720565 said
# only that 1912 bytes were allocated.
expect_caught "a-probe-that-does-not-name-the-iteration" "${UNIT_PROJECT}" \
  "The_probe_names_the_iteration_that_allocated" \
  "sed -i 's|  iteration {i}: {delta} bytes|  {i}: {delta}|' tests/Nordmann.LUI.Unit.Tests/Support/AllocationProbe.cs"

# A rule that forgives a one-off without measuring again (issue #285, ADR-0079): a one-off of the runtime inside
# the window — one iteration, 1832 to 7312 bytes, gone on the re-run — failed the rule of the similarity four
# times. It is forgiven only when the two windows after it are clean; forgiven at once, an allocation once in 150
# calls would pass.
expect_caught "the-rule-measures-one-window" "${UNIT_PROJECT}" \
  "An_allocation_that_comes_back_within_two_hundred_calls_fails_the_rule" \
  "sed -i 's|        measured = 1;|        measured = Windows;|' tests/Nordmann.LUI.Unit.Tests/Support/CleanWindow.cs"

# A rule that measures one window after a one-off (issue #285, ADR-0079): both windows after it have to be clean.
expect_caught "the-rule-measures-one-window-after-a-one-off" "${UNIT_PROJECT}" \
  "An_allocation_that_comes_back_within_two_hundred_calls_fails_the_rule" \
  "sed -i 's|while (measured < Windows)|while (measured < 2)|' tests/Nordmann.LUI.Unit.Tests/Support/CleanWindow.cs"

# A rule that forgives an allocation that recurs (issue #285, ADR-0079): only a first window with one allocating
# iteration is a one-off — two iterations are an allocation of the measure, not a one-off of the runtime.
expect_caught "the-rule-forgives-an-allocation-that-recurs" "${UNIT_PROJECT}" \
  "Two_allocating_iterations_in_one_window_are_no_one_off" \
  "sed -i 's|allocatingIterations(0) == 1|allocatingIterations(0) >= 1|' tests/Nordmann.LUI.Unit.Tests/Support/CleanWindow.cs"
