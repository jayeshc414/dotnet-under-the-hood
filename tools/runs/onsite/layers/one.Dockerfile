# One COPY: change one line of your code, and all of the libraries travel again
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY app .
ENTRYPOINT ["dotnet", "onsite.dll", "serve"]
