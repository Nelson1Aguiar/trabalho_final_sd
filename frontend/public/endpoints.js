export async function loadEndpoints(frontendUrl) {
  const response = await fetch(new URL("/config/endpoints.json", frontendUrl), { cache: "no-store" });
  if (!response.ok) throw new Error("Falha ao carregar os endereços dos serviços.");
  const endpoints = await response.json();
  for (const service of ["users", "queues", "visits", "reports", "notifications"]) {
    const url = new URL(endpoints[service]);
    if (!["http:", "https:"].includes(url.protocol) || url.origin !== endpoints[service]) {
      throw new Error("Endereço inválido para " + service);
    }
  }
  return endpoints;
}

export function apiUrl(endpoints, path) {
  const [service] = path.split(/[/?]/, 1);
  return new URL("/api/" + path, endpoints[service]);
}
