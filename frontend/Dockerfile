FROM node:24-bookworm-slim AS build
WORKDIR /frontend
COPY package.json package-lock.json .npmrc ./
RUN npm ci
COPY . .
RUN npm run build

FROM nginx:stable-alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /frontend/dist/rentaflow/browser/ /usr/share/nginx/html/
EXPOSE 80

