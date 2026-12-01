import { defineRailway, project, service, volume } from "railway/iac";

// Limit this file to the game service and its existing save volume.
export const partial = "pwa-game-server";

export default defineRailway(() => {
  const saves = volume("pwa-game-server-volume", {
    alerts: { usage: { "100": {}, "80": {}, "95": {} } },
    allowOnlineResize: true,
    region: "asia-southeast1-eqsg3a",
    sizeMB: 5000,
  });
  const game = service("pwa-game-server", {
    build: { buildEnvironment: "V3", builder: "DOCKERFILE", dockerfilePath: "Dockerfile" },
    healthcheck: "/health",
    healthcheckTimeout: 120,
    replicas: { "asia-southeast1-eqsg3a": 1 },
    deploy: { restartPolicyType: "ON_FAILURE", restartPolicyMaxRetries: 5, sleepApplication: false },
    volumeMounts: { "/data": saves },
  });
  // Retain server-side secrets. Do not import values or manage variables through this file.
  return project("PersistentWorldArcher", { variables: { managed: false }, resources: [game, saves] });
});
