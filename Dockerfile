FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY ["Quanlyvatochucbaucu.csproj", "./"]
RUN dotnet restore "Quanlyvatochucbaucu.csproj"

COPY . .
RUN dotnet publish "Quanlyvatochucbaucu.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app
EXPOSE 80

ENV ASPNETCORE_URLS=http://+:80
ENV ASPNETCORE_ENVIRONMENT=Production
ENV DISABLE_HTTPS_REDIRECT=true
ENV TZ=Asia/Ho_Chi_Minh

COPY --from=build /app/publish .
RUN mkdir -p /app/wwwroot/uploads/candidates /app/data

ENTRYPOINT ["dotnet", "Quanlyvatochucbaucu.dll"]
