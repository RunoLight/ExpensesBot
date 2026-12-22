# Build context: repository root
#   docker build -f ExpensesBot.Worker/Dockerfile .

# The SDK runs on the build machine's own architecture and cross-compiles for the target.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY ExpensesBot.Data/ExpensesBot.Data.csproj ExpensesBot.Data/
COPY ExpensesBot.Data.Postgres/ExpensesBot.Data.Postgres.csproj ExpensesBot.Data.Postgres/
COPY ExpensesBot.ServiceDefaults/ExpensesBot.ServiceDefaults.csproj ExpensesBot.ServiceDefaults/
COPY ExpensesBot.Worker/ExpensesBot.Worker.csproj ExpensesBot.Worker/
RUN dotnet restore ExpensesBot.Worker/ExpensesBot.Worker.csproj -a $TARGETARCH

COPY ExpensesBot.Data/ ExpensesBot.Data/
COPY ExpensesBot.Data.Postgres/ ExpensesBot.Data.Postgres/
COPY ExpensesBot.ServiceDefaults/ ExpensesBot.ServiceDefaults/
COPY ExpensesBot.Worker/ ExpensesBot.Worker/
# .git is not in the build context: CI passes the commit so /version can report it.
ARG SOURCE_REVISION=
RUN dotnet publish ExpensesBot.Worker/ExpensesBot.Worker.csproj -c Release -a $TARGETARCH -o /app --no-restore     -p:SourceRevisionId=$SOURCE_REVISION

# aspnet, not runtime: ServiceDefaults (OpenTelemetry, health checks) uses the ASP.NET Core framework.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN mkdir /data && chown "$APP_UID" /data
VOLUME /data

ENV ConnectionStrings__ExpensesDatabase="Data Source=/data/expenses.db"

COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "ExpensesBot.Worker.dll"]
