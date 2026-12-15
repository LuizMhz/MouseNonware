<#
.SYNOPSIS
    Publica uma versão nova do MouseNonware no GitHub (Fase 7).

.DESCRIPTION
    Testes -> compila o .exe (Release, arquivo único) -> assina com a chave PRIVADA (que fica só neste PC)
    -> confere a assinatura com a chave pública do app -> envia o código -> cria a etiqueta vX.Y.Z e a
    Release com o .exe e o .sig. O app de quem usa baixa essa Release sozinho ao abrir.

    A versão vem do Directory.Build.props (<Version>). Mude ela antes de publicar.

.PARAMETER Notas
    O que mudou nesta versão (aparece no aviso "Atualizado para..." e na página da Release).

.PARAMETER Ensaio
    Faz tudo, menos enviar ao GitHub (para testar o script).

.EXAMPLE
    .\tools\publicar.ps1 -Notas "Corrige o aviso de mouse ao abrir."
#>
param(
    [Parameter(Mandatory = $true)][string]$Notas,
    [string]$PastaDaChave = (Join-Path $env:USERPROFILE '.mousenonware-assinatura'),
    [switch]$Ensaio
)

$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
Set-Location $raiz

function Pare([string]$motivo) { Write-Host "PAROU: $motivo" -ForegroundColor Red; exit 1 }
function Passo([string]$texto) { Write-Host "`n== $texto" -ForegroundColor Cyan }

# 1. Conferências antes de tudo
Passo 'Conferindo versão, chave e Git'
[xml]$props = Get-Content (Join-Path $raiz 'Directory.Build.props')
$versao = ($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
if (-not ($versao -match '^\d+\.\d+\.\d+$')) { Pare "versão inválida no Directory.Build.props: '$versao'" }
$etiqueta = "v$versao"
$chave = Join-Path $PastaDaChave 'assinatura-privada.pem'
if (-not (Test-Path $chave)) { Pare "não achei a chave privada em $chave" }
if ((git branch --show-current) -ne 'main') { Pare 'publique a partir da branch main' }
if (git status --porcelain) { Pare 'há mudanças sem commit; faça o commit antes de publicar' }
git fetch --tags --quiet origin
if (git tag --list $etiqueta) { Pare "a etiqueta $etiqueta já existe; aumente a <Version> no Directory.Build.props" }
Write-Host "Versão $versao, chave em $PastaDaChave"

# 2. Testes (os de integração com o Windows real ficam de fora: dependem da carga da máquina)
Passo 'Rodando os testes'
foreach ($t in 'tests\MouseNonware.Tests', 'tests\MouseNonware.App.Tests') {
    dotnet test $t -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { Pare "testes falharam em $t" }
}

# 3. Compilar o .exe
Passo 'Compilando o .exe (Release, arquivo único)'
$saida = Join-Path $raiz "artifacts\release\$versao"
if (Test-Path $saida) { Remove-Item $saida -Recurse -Force }
dotnet publish src\MouseNonware.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o $saida --nologo -v q
if ($LASTEXITCODE -ne 0) { Pare 'a compilação falhou' }
$exe = Join-Path $saida 'MouseNonware.exe'
$sig = Join-Path $saida 'MouseNonware.exe.sig'

# 4. Assinar e conferir com a chave pública que está DENTRO do app
Passo 'Assinando'
dotnet run --project tools\MouseNonware.Release -c Release -v q -- sign $exe $versao $chave $sig
if ($LASTEXITCODE -ne 0) { Pare 'a assinatura falhou' }
$publica = (Get-Content (Join-Path $PastaDaChave 'assinatura-publica.txt') -Raw).Trim()
$noApp = Select-String -Path (Join-Path $raiz 'src\MouseNonware.App\Services\UpdateKeys.cs') -Pattern $publica -SimpleMatch -Quiet
if (-not $noApp) { Pare 'a chave pública do app (UpdateKeys.cs) não é a desta chave privada' }
dotnet run --project tools\MouseNonware.Release -c Release -v q -- verify $exe $versao $sig $publica
if ($LASTEXITCODE -ne 0) { Pare 'a assinatura não confere' }

if ($Ensaio) {
    Passo "Ensaio: nada foi enviado. Arquivos em $saida"
    exit 0
}

# 5. Enviar e publicar
Passo "Publicando $etiqueta no GitHub"
git push origin main
if ($LASTEXITCODE -ne 0) { Pare 'git push falhou' }
git tag -a $etiqueta -m "MouseNonware $versao"
git push origin $etiqueta
if ($LASTEXITCODE -ne 0) { Pare 'envio da etiqueta falhou' }
$arquivoNotas = Join-Path $saida 'notas.md'
Set-Content -Path $arquivoNotas -Value $Notas -Encoding UTF8
gh release create $etiqueta $exe $sig --title "MouseNonware $versao" --notes-file $arquivoNotas --latest
if ($LASTEXITCODE -ne 0) { Pare 'gh release create falhou' }
Passo "Pronto: MouseNonware $versao publicado. O app de quem usa atualiza na próxima vez que abrir."
