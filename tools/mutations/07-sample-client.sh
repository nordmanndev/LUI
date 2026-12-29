# The client of the sample (SampleClientTests).
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# The client of the sample (PR-011, ADR-0027). Each mutation is a thing that would go wrong on a tired day, and the
# guard `SampleClientTests` has to notice — the client has no build, so nothing else does.
SAMPLE_JS="samples/Lui.Sample/wwwroot/js"

# a module outside net/ calls fetch: the page has one fetch boundary
expect_caught "a-module-calls-fetch-outside-the-boundary" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~SampleClientTests" \
  "echo \"export const leak = () => fetch('/api/health');\" >> ${SAMPLE_JS}/core/format.js"

# a module writes HTML from a string
expect_caught "a-module-writes-html-from-a-string" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~SampleClientTests" \
  "echo \"export const leak = (node, text) => { node.innerHTML = text; };\" >> ${SAMPLE_JS}/core/format.js"

# the vendored library is edited without its provenance
expect_caught "the-vendored-library-is-edited" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~SampleClientTests" \
  "echo '// edited' >> ${SAMPLE_JS}/vendor/flexdatalist.es.js"

# a low-level module reaches up into a panel
expect_caught "core-imports-a-panel" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~SampleClientTests" \
  "sed -i \"1i import '../panels/hits-panel.js';\" ${SAMPLE_JS}/core/format.js"

# the page gets an inline script (its policy would refuse it, but only in a browser)
expect_caught "the-page-gets-an-inline-script" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~SampleClientTests" \
  "sed -i 's|</head>|<script>window.x = 1</script></head>|' samples/Lui.Sample/wwwroot/index.html"
