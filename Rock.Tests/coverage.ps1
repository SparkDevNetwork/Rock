# dotnet tool install -g dotnet-reportgenerator-globaltool
# dotnet tool install -g coverlet.console

param (
    [string]$tests = "Rock.Tests",
    [string]$include = "Rock"
)

coverlet bin\Debug\net472\Rock.Tests.exe `
    --target bin\Debug\net472\Rock.Tests.exe `
    --targetargs "--filter FullyQualifiedName~$tests" `
    --include "[Rock]$include.*" `
    --exclude "[Rock]Rock.Model.*" `
    --exclude "[Rock]Rock.Web.UI.*" `
    --skipautoprops `
    --format opencover `
    --exclude-assemblies-without-sources=None `
    --output bin\Debug\net472\opencover.xml

reportgenerator -reports:bin\Debug\net472\opencover.xml `
    -targetdir:.\bin\Debug\net472\coverage `
    -sourcedirs:..

# Invoke-Expression bin\Debug\net472\coverage\index.html
