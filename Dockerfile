# The HighSaber server for any 64-bit PC or ARM machine. How to use it: docs/HOSTING.md
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY server/ .
RUN dotnet publish HighSaber.Server -c Release -a $TARGETARCH --no-self-contained -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
RUN mkdir /data && chown $APP_UID /data
ENV DataFolder=/data Discovery=false ASPNETCORE_HTTP_PORTS=
VOLUME /data
EXPOSE 7490
USER $APP_UID
ENTRYPOINT ["dotnet", "HighSaber.Server.dll"]
