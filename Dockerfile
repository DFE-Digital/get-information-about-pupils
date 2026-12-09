FROM mcr.microsoft.com/dotnet/sdk:10.0.405-alpine3.24@sha256:044eb0d119adb0b9f8a2a9ad039742d61aa70ff17a8e9d67648464250da0193e AS build
WORKDIR /source

RUN apk add --no-cache gcompat

COPY . ./
RUN dotnet tool restore
RUN --mount=type=secret,id=nuget_config,target=/source/nuget.config,required=true \
    dotnet restore src/DfE.GIAP.Web/DfE.GIAP.Web.csproj --configfile /source/nuget.config && \
    dotnet restore src/DfE.GIAP.Worker/DfE.GIAP.Worker.csproj --configfile /source/nuget.config && \
    dotnet restore src/DfE.GIAP.Verification/DfE.GIAP.Verification.csproj --configfile /source/nuget.config
RUN dotnet publish src/DfE.GIAP.Web/DfE.GIAP.Web.csproj \
    --no-restore --configuration Release --output /publish
RUN dotnet publish src/DfE.GIAP.Worker/DfE.GIAP.Worker.csproj \
    --no-restore --configuration Release --output /publish-worker
RUN dotnet publish src/DfE.GIAP.Verification/DfE.GIAP.Verification.csproj \
    --no-restore --configuration Release --output /publish-verify
RUN --mount=type=secret,id=nuget_config,target=/source/nuget.config,required=true \
    dotnet ef migrations bundle --project src/DfE.GIAP.Core/DfE.GIAP.Core.csproj \
    --configuration Release --context GiapDbContext --output /efbundle

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine3.24@sha256:9dd98219c969bce690111b002347724bbcb903c4604ec3bd09b452ed640b816a
ARG GIT_SHA

COPY --from=build /publish/ /apps/web/
COPY --from=build /publish-worker/ /apps/worker/
COPY --from=build /publish-verify/ /apps/verify/
COPY --from=build /efbundle /apps/efbundle

RUN apk add --no-cache tzdata icu-data-full icu-libs
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
ENV GIT_SHA=${GIT_SHA}
ENV SENTRY_RELEASE=${GIT_SHA}
ENV ASPNETCORE_HTTP_PORTS=3000

USER $APP_UID
