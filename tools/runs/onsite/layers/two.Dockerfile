# Two: what other people have written, and what you've written yourself
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY others .
COPY ours .
ENTRYPOINT ["dotnet", "onsite.dll", "serve"]
