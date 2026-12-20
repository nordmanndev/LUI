# The release

> How a version of LUI reaches nuget.org (ADR-0048). The pipeline is `.github/workflows/publish.yml`; the owner does the
> five steps of the first section **once**, and the three of the second **for every release**. The tag is the release
> (ADR-0090): no one approves the push again.

## Once

1. **Make the repository public** — *Settings → General → Danger Zone → Change visibility*. SourceLink needs it so that
   the users of the package can step into the source.
2. **Create the environment `nuget`** — *Settings → Environments → New environment*, name `nuget`:
   - *Required reviewers*: none — the tag is the approval (ADR-0090); the policy of step 3 names the environment;
   - *Deployment branches and tags*: *Selected branches and tags* → add the tag rule `v*`.
3. **Add the policy on nuget.org** — log in, click the user name → *Trusted Publishing* → *Add policy*:
   - *Repository Owner* `nordmanndev`, *Repository* `LUI`, *Workflow File* `publish.yml` (the name only),
     *Environment* `nuget`;
   - the scope covers both packages, `Nordmann.LUI` and `Nordmann.LUI.Hosting` (a glob `Nordmann.LUI*`); they are on
     nuget.org since 0.1.0-alpha.
4. **Set the variable `NUGET_USER`** — *Settings → Secrets and variables → Actions → Variables*: the **user name** of the
   nuget.org account (the profile name, not the e-mail address).
5. **After the first release went out: delete the secret `NUGET_API_KEY`** — *Settings → Secrets and variables → Actions*.
   The pipeline does not read it any more; a key that is not needed is a key that can leak.

## For every release

1. **The release pull request is merged into `main`, and `main` is green.** LUI has one long-lived branch (ADR-0086): the
   release is a pull request on `main` that stamps the version and gives the CHANGELOG the section of the version
   (`## [0.1.0-alpha] — …`) with its date. It also ships the public API (ADR-0089): the lines of
   `PublicAPI.Unshipped.txt` of each package move to its `PublicAPI.Shipped.txt` — a member marked `*REMOVED*` in
   `Unshipped` takes its line out of `Shipped` — and `Unshipped` keeps only `#nullable enable`.
2. **The version** in `Directory.Build.props` is the version of the release: the line `<Version>`, with its suffix
   while it is a prerelease (`0.1.0-alpha`; ADR-0053, ADR-0088). The pipeline refuses a tag that disagrees. For
   `0.1.0` the suffix goes — the freeze of ADR-0026 begins with that tag.
   The lock files name the version of the projects they reference, so the restore in locked mode fails until they
   are written again: `dotnet restore Nordmann.LUI.slnx --force-evaluate`, in the same pull request.
3. **Tag the commit of `main`** and push the tag. The tag is the release (ADR-0090): the push to nuget.org follows by
   itself once the gates of every pull request are green again on the tagged commit (about fifteen minutes):

   ```bash
   git switch main && git pull
   git tag -a v0.1.0-alpha -m "LUI 0.1.0-alpha"
   git push origin v0.1.0-alpha
   ```

A tag on a commit that is not on `main` fails at once (*The tag is a release of main*). A failed gate fails the release
before anything is pushed. The packages of every release stay as an artifact of its run for 90 days.
