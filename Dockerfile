FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY Directory.Build.props NuGet.Config ./
COPY src ./src
RUN dotnet restore src/PaymentRecovery.Api/PaymentRecovery.Api.csproj
RUN dotnet publish src/PaymentRecovery.Api/PaymentRecovery.Api.csproj -c Release --no-restore -o /publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
RUN mkdir /app/.data && chown app:app /app/.data
COPY --from=build /publish .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Recovery__DatabasePath=/app/.data/recovery.db \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080
VOLUME /app/.data
USER app
ENTRYPOINT ["dotnet", "PaymentRecovery.Api.dll"]
