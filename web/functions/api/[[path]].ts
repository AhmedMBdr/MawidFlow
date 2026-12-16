interface Env {
  API_ORIGIN?: string;
  PROXY_SHARED_SECRET?: string;
}

export const onRequest: PagesFunction<Env> = async ({ request, env }) => {
  if (!env.API_ORIGIN || !env.PROXY_SHARED_SECRET) {
    return new Response(
      JSON.stringify({
        type: 'urn:mawidflow:problem:proxy-misconfigured',
        title: 'Bad Gateway',
        status: 502,
        detail: 'API proxy origin or shared secret is not configured.',
      }),
      {
        status: 502,
        headers: { 'content-type': 'application/problem+json; charset=utf-8' },
      },
    );
  }

  const incomingUrl = new URL(request.url);
  const targetUrl = new URL(
    `${env.API_ORIGIN.replace(/\/$/, '')}${incomingUrl.pathname}${incomingUrl.search}`,
  );

  const headers = new Headers(request.headers);
  headers.delete('X-MWF-Proxy-Secret');
  headers.set('X-MWF-Proxy-Secret', env.PROXY_SHARED_SECRET);
  headers.set('Host', targetUrl.host);

  const clientIp = request.headers.get('CF-Connecting-IP');
  if (clientIp) {
    headers.set('X-Forwarded-For', clientIp);
  }

  const hasBody = request.method !== 'GET' && request.method !== 'HEAD';
  return fetch(targetUrl.toString(), {
    method: request.method,
    headers,
    body: hasBody ? request.body : undefined,
    redirect: 'manual',
  });
};
