set -e
export PATH=/c/Users/nguye/AppData/Local/Temp/claude/5533083a9bf48040/34c4851c-81e8-4181-87ff-dcc05345e0fe/scratchpad/shim:$PATH
cd /d/WorkSpace/HNMO-s9int
[ -e client/web/node_modules ] || cmd //c mklink //J 'D:\WorkSpace\HNMO-s9int\client\web\node_modules' 'D:\WorkSpace\HNMO-local\client\web\node_modules'
export POSTGRES_DIR=/d/WorkSpace/hnmo-s9-pkg/postgres
export HNMO_S9_DATA_DIR=/d/WorkSpace/hnmo-s9-pkg/Data_S9
dotnet build server/src/Persistence/SourceGenerator/HNMO.Persistence.SourceGenerator.csproj -c Release -v q -nologo
rm -rf /d/WorkSpace/hnmo-s9int-pkg
bash client/web/tools/package-hnmo.sh "$PWD/server" win-x64 /d/WorkSpace/hnmo-s9int-pkg
mkdir -p /d/WorkSpace/hnmo-s9int-pkg/save
cp /d/WorkSpace/hnmo-s9-pkg/save/hnmo-settings.json /d/WorkSpace/hnmo-s9int-pkg/save/
echo PKGS9 DONE
