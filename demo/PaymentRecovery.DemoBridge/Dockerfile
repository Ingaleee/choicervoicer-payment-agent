FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY Directory.Build.props NuGet.Config ./
COPY src/PaymentRecovery.Domain ./src/PaymentRecovery.Domain
COPY src/PaymentRecovery.Application ./src/PaymentRecovery.Application
COPY demo/PaymentRecovery.DemoBridge ./demo/PaymentRecovery.DemoBridge
RUN dotnet publish demo/PaymentRecovery.DemoBridge/PaymentRecovery.DemoBridge.csproj -c Release -o /publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
RUN mkdir /app/.data && chown app:app /app/.data
COPY --from=build /publish .
ENV ASPNETCORE_URLS=http://127.0.0.1:5089 \
    RecoveryDemo__DatabasePath=/app/.data/demo-receipts.db \
    DOTNET_EnableDiagnostics=0
VOLUME /app/.data
USER app
ENTRYPOINT ["dotnet", "PaymentRecovery.DemoBridge.dll"]
