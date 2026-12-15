# Prueba de rendimiento/carga/estrés contra el backend QA desplegado de NEXO
# (http://nexo-backend.cluster.ebs.local), para verificar el tiempo de respuesta
# por petición y el comportamiento bajo 15 peticiones concurrentes, tras el ajuste
# reciente de rendimiento en el costeo (PR #542, batching de pisos/históricas en Mesa).
#
# Solo lee (GET): no crea ni modifica datos, así que no requiere limpieza posterior.
# Autenticación: header X-Portal-clsUsuario-Id con el id numérico resuelto para el
# usuario de pruebas en dbo.tblSAPUsuariosApp (IdentidadPortal), no usuario/contraseña
# directo contra NEXO.

$Base = "http://nexo-backend.cluster.ebs.local"
$Headers = @{ "X-Portal-clsUsuario-Id" = "10130" } # bquintero / AdminTarifasNEXO
$N = 15

$Endpoints = @(
    @{ Nombre = "biblioteca-sicetac (matriz)"; Path = "/api/biblioteca-sicetac?top=50" },
    @{ Nombre = "biblioteca-sicetac/filtros";  Path = "/api/biblioteca-sicetac/filtros" },
    @{ Nombre = "solicitudes/{id} costeo chico (22 lineas)"; Path = "/api/solicitudes/ae79631e-b9d0-4a3d-8829-eed2d33b8e25" },
    @{ Nombre = "solicitudes/{id} costeo grande (439 lineas)"; Path = "/api/solicitudes/565550f5-5418-4eda-943c-6f395d6900b5" },
    @{ Nombre = "servicios-conexos";           Path = "/api/servicios-conexos?pageSize=50" },
    @{ Nombre = "planes-cargue";               Path = "/api/planes-cargue?pageSize=50" }
)

function Invoke-Timed($uri, $headers) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $r = Invoke-WebRequest -Uri $uri -Headers $headers -UseBasicParsing -TimeoutSec 60
        $sw.Stop()
        [pscustomobject]@{ Ok = $true; Ms = $sw.Elapsed.TotalMilliseconds; Status = $r.StatusCode; Bytes = $r.RawContentLength }
    } catch {
        $sw.Stop()
        $status = $null
        if ($_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode }
        [pscustomobject]@{ Ok = $false; Ms = $sw.Elapsed.TotalMilliseconds; Status = $status; Bytes = 0 }
    }
}

function Get-Stats($times) {
    $sorted = $times | Sort-Object
    $count = $sorted.Count
    $p95idx = [Math]::Min($count - 1, [Math]::Ceiling($count * 0.95) - 1)
    [pscustomobject]@{
        Min = [Math]::Round(($sorted | Select-Object -First 1), 1)
        Max = [Math]::Round(($sorted | Select-Object -Last 1), 1)
        Avg = [Math]::Round(($sorted | Measure-Object -Average).Average, 1)
        P50 = [Math]::Round($sorted[[Math]::Floor($count/2)], 1)
        P95 = [Math]::Round($sorted[$p95idx], 1)
    }
}

$Resultados = @()

foreach ($ep in $Endpoints) {
    $uri = "$Base$($ep.Path)"
    Write-Output "=== $($ep.Nombre) ==="

    # --- Secuencial: tiempo de respuesta puro, una petición a la vez ---
    $seqTimes = @()
    $seqErrors = 0
    for ($i = 0; $i -lt $N; $i++) {
        $res = Invoke-Timed $uri $Headers
        if (-not $res.Ok -or $res.Status -ne 200) { $seqErrors++ }
        $seqTimes += $res.Ms
    }
    $seqStats = Get-Stats $seqTimes
    Write-Output "  Secuencial (15x1): min=$($seqStats.Min)ms avg=$($seqStats.Avg)ms p50=$($seqStats.P50)ms p95=$($seqStats.P95)ms max=$($seqStats.Max)ms errores=$seqErrors"

    # --- Concurrente: 15 peticiones simultáneas (carga/estrés), vía RunspacePool ---
    $scriptBlock = {
        param($uri, $headers)
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        try {
            $req = [System.Net.WebRequest]::Create($uri)
            foreach ($k in $headers.Keys) { $req.Headers.Add($k, $headers[$k]) }
            $req.Timeout = 60000
            $resp = $req.GetResponse()
            $status = [int]$resp.StatusCode
            $resp.Close()
            $sw.Stop()
            [pscustomobject]@{ Ok = $true; Ms = $sw.Elapsed.TotalMilliseconds; Status = $status }
        } catch {
            $sw.Stop()
            $status = $null
            if ($_.Exception.InnerException -and $_.Exception.InnerException.Response) {
                $status = [int]$_.Exception.InnerException.Response.StatusCode
            } elseif ($_.Exception.Response) {
                $status = [int]$_.Exception.Response.StatusCode
            }
            [pscustomobject]@{ Ok = $false; Ms = $sw.Elapsed.TotalMilliseconds; Status = $status }
        }
    }

    $pool = [runspacefactory]::CreateRunspacePool(1, $N)
    $pool.Open()
    $tasks = 1..$N | ForEach-Object {
        $ps = [powershell]::Create()
        $ps.RunspacePool = $pool
        [void]$ps.AddScript($scriptBlock).AddArgument($uri).AddArgument($Headers)
        [pscustomobject]@{ PS = $ps; Handle = $ps.BeginInvoke() }
    }
    $wallSw = [System.Diagnostics.Stopwatch]::StartNew()
    $concResults = foreach ($t in $tasks) {
        $t.PS.EndInvoke($t.Handle)
        $t.PS.Dispose()
    }
    $wallSw.Stop()
    $pool.Close()
    $pool.Dispose()

    $concTimes = $concResults | ForEach-Object { $_.Ms }
    $concErrors = ($concResults | Where-Object { -not $_.Ok -or $_.Status -ne 200 }).Count
    $concStats = Get-Stats $concTimes
    Write-Output "  Concurrente (15 a la vez): wall=$([Math]::Round($wallSw.Elapsed.TotalMilliseconds,1))ms min=$($concStats.Min)ms avg=$($concStats.Avg)ms p50=$($concStats.P50)ms p95=$($concStats.P95)ms max=$($concStats.Max)ms errores=$concErrors"
    Write-Output ""

    $Resultados += [pscustomobject]@{
        Endpoint = $ep.Nombre
        Path = $ep.Path
        Seq_Min = $seqStats.Min; Seq_Avg = $seqStats.Avg; Seq_P50 = $seqStats.P50; Seq_P95 = $seqStats.P95; Seq_Max = $seqStats.Max; Seq_Errores = $seqErrors
        Conc_Wall = [Math]::Round($wallSw.Elapsed.TotalMilliseconds,1); Conc_Min = $concStats.Min; Conc_Avg = $concStats.Avg; Conc_P50 = $concStats.P50; Conc_P95 = $concStats.P95; Conc_Max = $concStats.Max; Conc_Errores = $concErrors
    }
}

$Resultados | Format-Table -AutoSize | Out-String -Width 300 | Write-Output
$Resultados | ConvertTo-Json -Depth 5 | Out-File -FilePath "C:\tmp\nexo-qa-perf-results.json" -Encoding utf8
Write-Output "Resultados guardados en C:\tmp\nexo-qa-perf-results.json"
