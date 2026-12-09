# ==============================================================================
# Build stage (Node 22 + Vite production build)
# ==============================================================================
FROM node:22-alpine AS build
WORKDIR /app

# Skip heavy browser binary downloads during container image build
ENV CYPRESS_INSTALL_BINARY=0 \
    PLAYWRIGHT_SKIP_BROWSER_DOWNLOAD=1

COPY package*.json ./
RUN npm install --no-audit --no-fund

COPY . .

# Default to real backend (/api/* via nginx) when built for Docker
ARG VITE_USE_MOCK_API=false
ENV VITE_USE_MOCK_API=$VITE_USE_MOCK_API

RUN npm run build

# ==============================================================================
# Test stage (TypeScript check + Vitest suite inside Docker)
# ==============================================================================
FROM build AS test
CMD ["sh", "-c", "npm run lint && npm test"]

# ==============================================================================
# Runtime stage (Nginx static SPA + reverse proxy to api:8080)
# ==============================================================================
FROM nginx:alpine AS runtime
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80