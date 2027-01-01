# Built from the root of the repository: docker build -f matches/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY client/Assets/Strife/Practice client/Assets/Strife/Practice
COPY client/Assets/Strife/Resources/practice.json client/Assets/Strife/Resources/
COPY matches matches
RUN dotnet publish matches/matches.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
WORKDIR /app
COPY --from=build /app .
ENV DOTNET_gcServer=0 ASPNETCORE_URLS=http://0.0.0.0:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "matches.dll"]
