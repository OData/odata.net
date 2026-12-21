$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true
$script = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..\Update-ODataDependencies.ps1")).Path
$root = Join-Path ([IO.Path]::GetTempPath()) "odatanet-maintenance-$([Guid]::NewGuid().ToString('N'))"
$location = Get-Location
$environment = @{}
$variables = @("GITHUB_REPOSITORY", "GITHUB_OUTPUT", "UPDATE_SUMMARY", "VERSION_SUFFIX", "UPDATE_BODY", "MANAGED_FILES", "EXISTING_PULL_REQUEST", "EXISTING_BRANCH", "EXISTING_HEAD", "BASELINE_REF", "FIXTURE_REPOSITORY", "FIXTURE_ROOT", "FIXTURE_SCRIPT")
foreach ($name in $variables) { $environment[$name] = [Environment]::GetEnvironmentVariable($name) }
$cases = @(
    @{ Name = "rebuild" },
    @{ Name = "changed PR"; Error = "close maintenance PR #42" },
    @{ Name = "concurrent push"; Error = "Cannot rebuild the existing maintenance PR branch" },
    @{ Name = "rejected push"; Error = "Cannot rebuild the existing maintenance PR branch" },
    @{ Name = "no remaining updates"; Error = "No maintenance changes remain" },
    @{ Name = "unexpected product change"; Error = "Expected only managed dependency or revision-year changes" },
    @{ Name = "multiple PRs"; InspectError = "close the extra PRs" }
)

try {
    $null = New-Item -ItemType Directory -Path $root
    $runner = Join-Path $root "run.ps1"
    Set-Content -LiteralPath $runner -Value @'
param([string] $Phase)
$ErrorActionPreference = "Stop"
function gh {
    if ($args[0] -eq "api") { Get-Content -LiteralPath (Join-Path $env:FIXTURE_ROOT "inspection.json") -Raw; return }
    if ($args[0] -eq "pr" -and $args[1] -eq "view") { Get-Content -LiteralPath (Join-Path $env:FIXTURE_ROOT "pr.json") -Raw; return }
    if ($args[0] -eq "pr" -and $args[1] -eq "edit") { Add-Content -LiteralPath (Join-Path $env:FIXTURE_ROOT "edited.txt") -Value $args[2]; return }
    throw "Unexpected GitHub operation: $args"
}
& $env:FIXTURE_SCRIPT -Phase $Phase -RepositoryPath $env:FIXTURE_REPOSITORY -TargetBranch main
'@
    foreach ($case in $cases) {
        $directory = Join-Path $root $case.Name
        $repository = Join-Path $directory "target"
        $remote = Join-Path $directory "remote.git"
        $null = New-Item -ItemType Directory -Path $repository
        git init --quiet --bare $remote
        git -C $repository init --quiet -b main
        git -C $repository config core.autocrlf false
        git -C $repository config user.name Tests
        git -C $repository config user.email 41898282+github-actions[bot]@users.noreply.github.com
        git -C $repository remote add origin $remote
        $null = New-Item -ItemType Directory -Path (Join-Path $repository "src"), (Join-Path $repository "test"), (Join-Path $repository "tools\CustomMSBuild")
        $managedFile = "tools/CustomMSBuild/Versioning.props"
        Set-Content -LiteralPath (Join-Path $repository $managedFile) -Value '<Project><Version>1.0.0</Version></Project>'
        Set-Content -LiteralPath (Join-Path $repository "src\Library.cs") -Value "target product"
        Set-Content -LiteralPath (Join-Path $repository "test\Tests.cs") -Value "target test"
        git -C $repository add .
        git -C $repository commit --quiet -m initial
        $branch = "auto/update-odata-dependencies-main-old-version"
        git -C $repository switch --quiet -c $branch
        Set-Content -LiteralPath (Join-Path $repository $managedFile) -Value '<Project><Version>2.0.0</Version></Project>'
        Set-Content -LiteralPath (Join-Path $repository "src\Library.cs") -Value "manual product fix"
        Set-Content -LiteralPath (Join-Path $repository "test\Tests.cs") -Value "manual test fix"
        git -C $repository add .
        git -C $repository commit --quiet -m "manual fixes"
        $head = git -C $repository rev-parse HEAD
        git -C $repository push --quiet origin "HEAD:refs/heads/$branch"
        git -C $repository switch --quiet main
        Set-Content -LiteralPath (Join-Path $repository "target.txt") -Value "latest target changes"
        git -C $repository add .
        git -C $repository commit --quiet -m "advance target"
        git -C $repository push --quiet origin main
        $baseline = git -C $repository rev-parse HEAD
        $pr = @{ number = 42; html_url = "https://github.com/example/repo/pull/42"; head = @{ repo = @{ full_name = "example/repo" }; ref = $branch; sha = $head } }
        $prs = if ($case.Name -eq "multiple PRs") { @($pr, $pr) } else { @($pr) }
        ConvertTo-Json -InputObject @(@($prs)) -Depth 6 | Set-Content -LiteralPath (Join-Path $root "inspection.json")
        @{ state = "OPEN"; headRefName = $branch; headRefOid = $(if ($case.Name -eq "changed PR") { $baseline } else { $head }); baseRefName = "main"; isCrossRepository = $false; title = "old title"; body = "old body" } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $root "pr.json")
        $env:FIXTURE_ROOT = $root
        $env:FIXTURE_SCRIPT = $script
        $env:FIXTURE_REPOSITORY = $repository
        $env:GITHUB_REPOSITORY = "example/repo"
        $env:GITHUB_OUTPUT = Join-Path $directory "output.txt"
        $PSNativeCommandUseErrorActionPreference = $false
        $output = & pwsh -NoProfile -File $runner -Phase Inspect 2>&1
        $exitCode = $LASTEXITCODE
        $PSNativeCommandUseErrorActionPreference = $true
        if ($case.InspectError) {
            if ($exitCode -eq 0 -or !("$output".Contains($case.InspectError))) { throw "$($case.Name): unexpected inspection result: $output" }
            Write-Host "PASS: $($case.Name)"
            continue
        }
        if ($exitCode -ne 0) { throw "$($case.Name): inspection failed: $output" }
        if ((git -C $repository rev-parse HEAD) -cne $baseline) { throw "Inspection checked out the old maintenance branch." }
        $outputs = Get-Content -LiteralPath $env:GITHUB_OUTPUT
        foreach ($expected in @("target-head=$baseline", "pull-request=42", "branch=$branch", "head=$head")) {
            if ($expected -cnotin $outputs) { throw "Missing inspection output: $expected" }
        }
        $env:EXISTING_PULL_REQUEST = "42"
        $env:EXISTING_BRANCH = $branch
        $env:EXISTING_HEAD = $head
        $env:BASELINE_REF = $baseline
        $env:UPDATE_SUMMARY = "Update dependencies"
        $env:VERSION_SUFFIX = "dependency-3.0.0"
        $env:UPDATE_BODY = "Dependency update"
        $env:MANAGED_FILES = ConvertTo-Json -InputObject @($managedFile) -Compress
        if ($case.Name -ne "no remaining updates") { Set-Content -LiteralPath (Join-Path $repository $managedFile) -Value '<Project><Version>3.0.0</Version></Project>' }
        if ($case.Name -eq "unexpected product change") { Set-Content -LiteralPath (Join-Path $repository "src\Library.cs") -Value "unvalidated" }
        if ($case.Name -eq "concurrent push") { git -C $repository push --quiet --force origin "$($baseline):refs/heads/$branch" }
        if ($case.Name -eq "rejected push") { git "--git-dir=$remote" config receive.denyNonFastForwards true }
        $before = git "--git-dir=$remote" rev-parse "refs/heads/$branch"
        $PSNativeCommandUseErrorActionPreference = $false
        $output = & pwsh -NoProfile -File $runner -Phase Publish 2>&1
        $exitCode = $LASTEXITCODE
        $PSNativeCommandUseErrorActionPreference = $true
        $after = git "--git-dir=$remote" rev-parse "refs/heads/$branch"
        if ($case.Error) {
            if ($exitCode -eq 0 -or !("$output".Contains($case.Error))) { throw "$($case.Name): unexpected publication result: $output" }
            if ($after -cne $before) { throw "Failed refresh changed the remote branch." }
            if ($case.Name -in @("concurrent push", "rejected push", "no remaining updates") -and !("$output".Contains("close maintenance PR #42"))) { throw "Missing reviewer close instruction: $output" }
        }
        else {
            if ($exitCode -ne 0) { throw "Rebuild failed: $output" }
            if ((git "--git-dir=$remote" rev-parse "$after^") -cne $baseline) { throw "Rebuilt commit is not based on the latest target." }
            if ((git "--git-dir=$remote" show "$($after):src/Library.cs") -cne "target product") { throw "Manual product fixes were retained." }
            if ((git "--git-dir=$remote" show "$($after):test/Tests.cs") -cne "target test") { throw "Manual test fixes were retained." }
            if ((git "--git-dir=$remote" diff --name-only $baseline $after) -cne $managedFile) { throw "Rebuild contains unexpected changes." }
            if ((Get-Content -LiteralPath (Join-Path $root "edited.txt")) -cne "42") { throw "The existing PR was not updated." }
        }
        if (Test-Path -LiteralPath (Join-Path $root "edited.txt")) { Remove-Item -LiteralPath (Join-Path $root "edited.txt") }
        Write-Host "PASS: $($case.Name)"
    }
    Write-Host "$($cases.Count) maintenance PR regression cases passed."
}
finally {
    Set-Location -LiteralPath $location
    foreach ($name in $variables) { [Environment]::SetEnvironmentVariable($name, $environment[$name]) }
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
