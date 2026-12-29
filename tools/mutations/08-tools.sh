# The guards that are commands and not tests — the tutorial check, the check of the controls, the run under load — and the clean tree.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# A block of the tutorial that does not compile (issue #128): the guard compiles the blocks of the
# documentation and compares what they print with the pages — a block that names an API the
# library does not have has to fail the lane.
expect_command_caught "a-tutorial-block-that-does-not-compile" \
  "${PYTHON} tools/tutorial-check.py" \
  "sed -i 's|index.SingleWord()|index.SingleWordTypo()|' docs/tutorial/01-first-index.md" \
  "docs/tutorial/01-first-index.md"

# A page of the tutorial that says something else than the code does (issue #128): the text block
# of the page is the output of the block above it, and the guard compares the two.
expect_command_caught "a-tutorial-page-that-says-something-else" \
  "${PYTHON} tools/tutorial-check.py" \
  "sed -i 's|^1: vegan (120)\$|1: vegan (999)|' docs/tutorial/01-first-index.md" \
  "docs/tutorial/01-first-index.md"

# A step of the tutorial that breaks a later one (issue #328): the pages share one file, app.db, and run in their
# order. Step 2 makes a linked index with the name step 4 gives its embedded one — each page is right alone, and
# step 4 fails on the file step 2 left. A check that runs every page on a file of its own does not see it.
expect_command_caught "a-tutorial-step-that-breaks-a-later-one" \
  "${PYTHON} tools/tutorial-check.py" \
  "sed -i 's|\"recipe_titles\"|\"recipes\"|' docs/tutorial/02-your-own-data.md" \
  "docs/tutorial/04-many-entries.md: the program of the page failed"

# A control whose pattern is gone (issue #451): the line a control rewrites was changed, and its mutation changes nothing any
# more. The check of the controls has to say so and name the control — in seconds, before the long run says "no test
# caught it" about a test that was never asked.
expect_command_caught "a-control-whose-pattern-is-gone" \
  "bash tools/mutation-check.sh --check" \
  "sed -i 's|var buffer = stack;|var buffer  = stack;|' src/Nordmann.LUI/LuiSimilarity.cs" \
  "ngram-dice-allocates-its-buffer: the mutation changes nothing"

# A run that does not name the failing test (issue #154): the failure of that day was lost, because the
# output of the run was filtered, and what was left of it was the count. A procedure that keeps the whole
# output has to name the test that failed — the name is the answer the issue #154 is still missing.
expect_command_caught "a-run-that-does-not-name-the-failing-test" \
  "bash tools/load-run.sh --self-test" \
  "sed -i 's|printf(\"the failing test: %s|printf(\"a test failed:|' tools/load-run.sh" \
  "Nordmann.LUI.Integration.Tests.Catalog.A_test_that_failed"

# The clean trees stay green.
expect_pass "clean-tree-architecture" "${ARCHITECTURE_PROJECT}" "FullyQualifiedName~RepositoryLayoutTests"
expect_pass "clean-tree-unit" "${UNIT_PROJECT}" "FullyQualifiedName~NormalizerTests"
