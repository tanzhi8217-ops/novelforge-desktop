param(
    [string]$PythonExe,
    [ValidateRange(1,32)][int]$Threads = 8
)
$ErrorActionPreference = 'Stop'
if (-not $PythonExe) {
    $bundled = Join-Path $env:USERPROFILE '.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe'
    if (Test-Path -LiteralPath $bundled) { $PythonExe = $bundled }
    else { $PythonExe = (Get-Command python.exe -ErrorAction Stop).Source }
}
$PythonExe = (Resolve-Path -LiteralPath $PythonExe).Path
& $PythonExe -c "import sys, struct; assert sys.version_info[:2] in [(3,11),(3,12),(3,13)] and struct.calcsize('P')==8, 'Use 64-bit Python 3.11, 3.12 or 3.13.'"
if ($LASTEXITCODE -ne 0) {throw '需要 Python 3.11–3.13 64 位。'}
$root = Join-Path $env:LOCALAPPDATA 'NovelForgeTraining/trainer'
$packages = Join-Path $root 'packages'
$model = Join-Path $root 'qwen2.5-0.5b-instruct'
$revision = '7ae557604adf67be50417f59c2c2f167def9a775'
$sha = 'FDF756FA7FCBE7404D5C60E26BFF1A0C8B8AA1F72CED49E7DD0210FE288FB7FE'
New-Item -ItemType Directory -Force -Path $root,$model | Out-Null
$env:PIP_DISABLE_PIP_VERSION_CHECK = '1'
& $PythonExe -m pip install --target $packages --upgrade --index-url 'https://pypi.org/simple' --extra-index-url 'https://download.pytorch.org/whl/cpu' 'torch==2.7.1+cpu' 'transformers==4.53.3' 'accelerate==1.9.0' 'peft==0.16.0' 'safetensors==0.6.2'
if ($LASTEXITCODE -ne 0) { throw 'Python 依赖安装失败。' }

$files = 'config.json','generation_config.json','tokenizer.json','tokenizer_config.json','vocab.json','merges.txt','model.safetensors','LICENSE'
foreach ($name in $files) {
    $destination = Join-Path $model $name
    if (Test-Path -LiteralPath $destination) {
        if ($name -ne 'model.safetensors' -or (Get-FileHash -LiteralPath $destination).Hash -eq $sha) { continue }
    }
    $staged = $destination + '.part'
    curl.exe --fail --location --retry 3 --output $staged "https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct/resolve/$revision/$name"
    if ($LASTEXITCODE -ne 0) { throw "下载失败：$name" }
    if ($name -eq 'model.safetensors' -and (Get-FileHash -LiteralPath $staged).Hash -ne $sha) { throw '基础权重 SHA256 校验失败。' }
    Move-Item -LiteralPath $staged -Destination $destination -Force
}
$env:PYTHONPATH = $packages
& $PythonExe -s -c "import torch, transformers, peft; print(torch.__version__, transformers.__version__, peft.__version__)"
if ($LASTEXITCODE -ne 0) { throw '运行环境验证失败。' }
$config = @{Python=$PythonExe;Packages=$packages;Model=$model;Revision=$revision;Threads=$Threads} | ConvertTo-Json
$path = Join-Path $root 'runtime.json'
[IO.File]::WriteAllText($path,$config,[Text.UTF8Encoding]::new($false))
Write-Output '训练运行环境已就绪。重开网文工坊，点击「文风与训练」。'

