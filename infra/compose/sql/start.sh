#!/bin/sh
set -eu
# Docker cannot keep the SQL initialization password out of sqlservr's environment;
# it stays out of Compose interpolation, inspect Config.Env, arguments and logs.
MSSQL_SA_PASSWORD="$(cat /run/deployment/sa-password)"
export MSSQL_SA_PASSWORD
exec /opt/mssql/bin/launch_sqlservr.sh /opt/mssql/bin/sqlservr
