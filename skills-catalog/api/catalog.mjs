export default async function handler(req, res) {
  if (req.method !== "GET") return res.status(405).end();
  const query = typeof req.query.q === "string" ? req.query.q.trim() : "";
  if (query.length > 120) return res.status(400).json({ error: "invalid_query" });
  const token = process.env.VERCEL_OIDC_TOKEN;
  if (!token) return res.status(503).json({ error: "oidc_unavailable" });
  const endpoint = new URL(query ? "https://skills.sh/api/v1/skills/search" : "https://skills.sh/api/v1/skills");
  if (query) {
    endpoint.searchParams.set("q", query);
    endpoint.searchParams.set("limit", "16");
  } else {
    endpoint.searchParams.set("view", "trending");
    endpoint.searchParams.set("per_page", "16");
  }
  try {
    const upstream = await fetch(endpoint, { headers: { Authorization: "Bearer " + token },
      signal: AbortSignal.timeout(12000) });
    if (!upstream.ok) return res.status(upstream.status === 429 ? 429 : 502).json({ error: "skills_catalog_unavailable" });
    const payload = await upstream.json();
    res.setHeader("Cache-Control", "public, s-maxage=60, stale-while-revalidate=300");
    return res.status(200).json({ data: payload.data });
  } catch {
    return res.status(502).json({ error: "skills_catalog_unavailable" });
  }
}
