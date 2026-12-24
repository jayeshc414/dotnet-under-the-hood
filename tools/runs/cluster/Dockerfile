FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY bin/publish .
ENTRYPOINT ["dotnet", "cluster.dll"]
