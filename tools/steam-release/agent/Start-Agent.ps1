$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here

if (-not (Test-Path "$here\.venv\Scripts\python.exe")) {
  python -m venv .venv
  & "$here\.venv\Scripts\python.exe" -m pip install -r requirements.txt
}

if (-not (Test-Path "$here\config.env")) {
  Write-Host "缺少 agent\config.env。从 tools\steam-release\config.example.env 复制并填写。"
  exit 1
}

& "$here\.venv\Scripts\python.exe" "$here\agent.py"
