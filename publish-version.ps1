#requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param()
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    function Invoke-ReleaseGit {
        $result = & git @args
        if ($LASTEXITCODE -ne 0) { throw "Git 命令失败，发布已停止。" }
        return $result
    }
    if ((Invoke-ReleaseGit branch --show-current) -cne 'main') { throw '请从 main 发布。' }
    if (Invoke-ReleaseGit status --porcelain) { throw '请先检查并提交源码，工作区必须干净。' }
    $commit = Invoke-ReleaseGit rev-parse HEAD
    $source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'client\Main.cs'))
    $version = [regex]::Match($source,'AssemblyFileVersion\("(\d+\.\d+\.\d+)\.0"\)').Groups[1].Value
    if (!$version -or !$source.Contains('AssemblyVersion("'+$version+'.0")')) { throw '请统一客户端的两个版本号。' }
    $tag = "v$version"
    $remote = Invoke-ReleaseGit remote get-url --push origin
    if ($remote -notmatch '^(https://github\.com/|git@github\.com:)[\w.-]+/[\w.-]+$') { throw '请核对 GitHub origin 地址。' }
    if (Invoke-ReleaseGit ls-remote --tags origin "refs/tags/$tag") { throw "$tag 已存在，请提高版本号。" }
    $main = Invoke-ReleaseGit ls-remote --heads origin refs/heads/main
    if (!$main) { throw '找不到远端 main。' }
    $base = ($main -split '\s+')[0]
    Invoke-ReleaseGit merge-base --is-ancestor $base $commit
    # Check intermediate commits too. Removing an accidental secret in a later commit does not hide its history.
    foreach ($rev in @($commit) + @(Invoke-ReleaseGit rev-list "$base..$commit")) {
        $unsafe = Invoke-ReleaseGit ls-tree -r --name-only $rev |
            Where-Object { $_ -match '(^|/)(\.wrangler|node_modules|\.env|\.dev\.vars|server\.txt|profile\.txt|Endpoints\.local\.cs|releases/(public|content|snapshots|wrangler\.jsonc))(/|$)|\.(pfx|pem|key|bin|exe|dll|zip|xml|local\.json)$' }
        if ($unsafe) { throw "提交 $rev 含本地配置或构建产物，请检查。" }
        $matchesFound = & git grep -IlE '(https|wss)://[a-zA-Z0-9.-]+\.(workers|pages)\.dev' $rev -- client releases backup server
        if ($LASTEXITCODE -gt 1) { throw '地址检查失败。' }
        if ($matchesFound) {
            $realUrls = & git grep -IohE '(https|wss)://[a-zA-Z0-9.-]+\.(workers|pages)\.dev' $rev -- client releases backup server |
                Where-Object { $_ -notmatch '\.example\.workers\.dev$' }
            if ($LASTEXITCODE -gt 1 -or $realUrls) { throw "提交 $rev 可能带有云服务地址，请检查。" }
        }
    }
    if ($PSCmdlet.ShouldProcess("$remote main $tag", '推送已提交的源码及版本标签并触发 GitHub 发布')) {
        Invoke-ReleaseGit push --atomic origin "${commit}:refs/heads/main" "${commit}:refs/tags/$tag"
        Write-Host "$tag 已推送，请在 GitHub Actions 查看 Windows 编译和发布结果。"
    }
} finally {
    Pop-Location
}
