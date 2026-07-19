# TeacherOS — single-image deployment for a LibreOffice-capable host (VPS / container
# platform). Unlike the IIS/FTP path (docs/deployment.md), this image bundles headless
# LibreOffice **and Arabic fonts**, so uploaded Word/PowerPoint files convert to PDF with
# correctly shaped, right-to-left Arabic (missing Arabic fonts are what produce the
# "disconnected / reversed letters" symptom).

# ---- Stage 1: build the Angular SPA -----------------------------------------------------
FROM node:22-bookworm-slim AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
RUN npx ng build --configuration production

# ---- Stage 2: publish the .NET API ------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/TeacherOS.Api/TeacherOS.Api.csproj -c Release -o /publish
# Bundle the SPA into wwwroot (same single-site layout as the IIS deploy).
COPY --from=web /web/dist/teacheros-web/browser/ /publish/wwwroot/

# ---- Stage 3: runtime + LibreOffice + Arabic fonts --------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

# libreoffice-writer/impress -> .docx/.pptx conversion filters.
# fonts-noto-core -> Noto Sans/Naskh/Kufi Arabic (the shaping fix, verified) + Latin.
# fonts-liberation -> Arial/Times metric-compatible fonts so MS-authored docs lay out faithfully.
# fontconfig -> lets LibreOffice discover the installed fonts.
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        libreoffice-writer \
        libreoffice-impress \
        fonts-noto-core \
        fonts-liberation \
        fontconfig \
    && fc-cache -f \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /publish ./

# .NET listens on 8080 by default in-container; the platform maps it to 80/443 at the edge.
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DocumentConversion__Enabled=true \
    DocumentConversion__SofficePath=soffice
EXPOSE 8080

# Uploaded files live here; mount a persistent volume at /app/storage so they survive redeploys.
VOLUME ["/app/storage"]

ENTRYPOINT ["dotnet", "TeacherOS.Api.dll"]
