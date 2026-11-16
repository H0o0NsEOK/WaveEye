<#
  휴대폰 분석용 OpenCV 안드로이드판(AAR) 내려받기

  왜 필요한가:
    앱의 호흡수 계산이 서버와 같은 OpenCV Farneback을 쓰려면 OpenCV 안드로이드판이 필요하다.
    파일이 123MB라 GitHub(파일당 100MB 제한)에 올리지 않고, 각자 PC에서 이 스크립트로 한 번 받는다.
    파일이 없으면 앱 빌드가 멈추고 이 스크립트를 실행하라고 알려 준다(WaveEye.csproj의 WaveEyeCheckOpenCv).

  사용법 (저장소 최상위 WaveEye 폴더에서):
    powershell -ExecutionPolicy Bypass -File .\app\scripts\get-opencv.ps1

  받는 곳: Maven Central 공식 배포(org.opencv:opencv:4.14.0, 서버 Colab과 같은 버전). 받은 뒤 공식 SHA-1과 비교한다.
#>
$ErrorActionPreference = 'Stop'
$version = '4.14.0'
$expectedSha1 = '1079eab209c1cf3bc94e20ff29cfe4fda33efd58'   # Maven Central opencv-4.14.0.aar.sha1 (2026-11-13 확인)
$url = "https://repo1.maven.org/maven2/org/opencv/opencv/$version/opencv-$version.aar"
$libs = Join-Path $PSScriptRoot '..\libs'
$target = Join-Path $libs "opencv-$version.aar"

New-Item -ItemType Directory -Force $libs | Out-Null
if (Test-Path $target) {
    $sha = (Get-FileHash $target -Algorithm SHA1).Hash.ToLower()
    if ($sha -eq $expectedSha1) { Write-Host "이미 있습니다: $target"; exit 0 }
    Write-Host "기존 파일의 체크섬이 달라 다시 받습니다."
}

Write-Host "내려받는 중 (약 123MB): $url"
$tmp = "$target.download"
Invoke-WebRequest -Uri $url -OutFile $tmp -UseBasicParsing
$sha = (Get-FileHash $tmp -Algorithm SHA1).Hash.ToLower()
if ($sha -ne $expectedSha1) {
    Remove-Item $tmp
    throw "체크섬이 다릅니다(받은 파일 $sha). 받은 파일을 지웠습니다. 다시 시도하세요."
}
Move-Item -Force $tmp $target
Write-Host "완료: $target (SHA-1 확인됨)"
