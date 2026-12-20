# Run from the repository root. CI deploys only the fresh Release output.
param([switch]$UpdateHosted)

$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    # dotnet publish may leave deleted routes in a reused output folder.
    # Keep the last staging folder under obj, outside the site we upload.
    $obj = Join-Path $PSScriptRoot 'obj'
    $stage = Join-Path $obj 'pages'
    if ((Test-Path -LiteralPath $obj) -and (Get-Item -LiteralPath $obj).LinkType) {
        throw 'Expected a project-local obj directory.'
    }
    if (Test-Path -LiteralPath $stage) {
        if ((Resolve-Path -LiteralPath $stage).Path -ne $stage -or (Get-Item -LiteralPath $stage).LinkType) {
            throw 'Expected a project-local obj/pages directory.'
        }
        Move-Item -LiteralPath $stage -Destination (Join-Path $obj ('previous-stage-' + [guid]::NewGuid()))
    }

    dotnet publish CrewHop.Portal.csproj -c Release -o obj/pages
    if ($LASTEXITCODE -ne 0) { throw "Release publish failed." }

    # One base path for all entry points. Keep wwwroot/index.html rooted at / for local development.
    $root = Join-Path $PSScriptRoot 'obj/pages/wwwroot'
    $index = Get-Content -Raw -LiteralPath 'wwwroot/index.html'
    if (!$index.Contains('<base href="/" />')) { throw 'Missing local base path in index.html.' }
    $html = $index.Replace('<base href="/" />', '<base href="/crewhop/" />')
    # Make the deployed revision visible in page source without changing the UI.
    if ($env:GITHUB_SHA -match '^[0-9a-f]{40}$') {
        $html = $html.Replace('</head>', "    <meta name=`"crewhop-revision`" content=`"$env:GITHUB_SHA`" />`n</head>")
    }
    foreach ($file in 'index.html', '404.html', '200.html') {
        [IO.File]::WriteAllText("$root/$file", $html)
    }

    # Give known routes a real index so direct visits and refreshes work on a static host.
    foreach ($page in Get-ChildItem -Path 'Pages/*.razor') {
        foreach ($match in Select-String -Path $page.FullName -Pattern '^@page "/([a-z-]+)"') {
            $route = $match.Matches[0].Groups[1].Value
            New-Item -ItemType Directory -Path "$root/$route" -Force | Out-Null
            [IO.File]::WriteAllText("$root/$route/index.html", $html)
        }
    }

    if ($UpdateHosted) {
        # Preserve the old snapshot outside Git. Overlaying a new publish would
        # keep obsolete runtime bundles and routes in the checked-in site.
        $hosted = Join-Path $PSScriptRoot 'hosted'
        if (Test-Path -LiteralPath $hosted) {
            $previous = Join-Path $PSScriptRoot ('obj/previous-pages-' + [guid]::NewGuid())
            if ((Resolve-Path -LiteralPath $hosted).Path -ne $hosted -or
                (Get-Item -LiteralPath $hosted).LinkType -or (Get-Item -LiteralPath "$PSScriptRoot/obj").LinkType) {
                throw 'Expected project-local hosted and obj directories.'
            }
            Move-Item -LiteralPath $hosted -Destination $previous
        }
        New-Item -ItemType Directory -Path $hosted | Out-Null
        Copy-Item -Path "$root/*" -Destination 'hosted' -Recurse -Force
    }
}
finally {
    Pop-Location
}
