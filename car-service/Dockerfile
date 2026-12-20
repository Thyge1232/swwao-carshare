FROM node:20

WORKDIR /app

COPY car-service/package*.json ./
RUN npm install

COPY car-service/ .

RUN npm run build

EXPOSE 3001

CMD ["node", "dist/server.js"]