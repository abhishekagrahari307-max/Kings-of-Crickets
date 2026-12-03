# Kings of Cricket — Phase 2 game server
FROM node:22-alpine AS builder
WORKDIR /app
COPY package*.json ./
RUN npm ci --no-audit --no-fund
COPY tsconfig.json ./
COPY src ./src
COPY tests ./tests
RUN npm run build

FROM node:22-alpine
WORKDIR /app
ENV NODE_ENV=production
COPY package*.json ./
RUN npm ci --omit=dev --no-audit --no-fund && npm cache clean --force
# tsc emits to dist/src (rootDir is the project root) — the entry point is dist/src/index.js, not dist/index.js
COPY --from=builder /app/dist/src ./dist/src
COPY migrations ./migrations
USER node
EXPOSE 8090
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s CMD wget -qO- "http://127.0.0.1:${PORT:-8090}/v1/health" || exit 1
CMD ["node", "dist/src/index.js"]
