export class ApiError extends Error {
  constructor(
    public readonly status: number,
    message: string,
    /** Per-field validation messages from a 400 problem response, keyed by field name. */
    public readonly fields: Record<string, string[]> = {},
  ) {
    super(message);
  }
}

/** JSON fetch against the same-origin API. Mutations carry X-PlayHub, which the server requires (CSRF guard). */
export async function api<T>(path: string, init: RequestInit & { json?: unknown } = {}): Promise<T> {
  const { json, headers, ...rest } = init;
  const response = await fetch(path, {
    credentials: "same-origin",
    ...rest,
    headers: {
      Accept: "application/json",
      "X-PlayHub": "1",
      ...(json !== undefined ? { "Content-Type": "application/json" } : {}),
      ...headers,
    },
    body: json !== undefined ? JSON.stringify(json) : rest.body,
  });

  if (!response.ok) {
    let message = response.statusText || "Request failed";
    let fields: Record<string, string[]> = {};
    try {
      const problem = (await response.json()) as { title?: string; detail?: string; errors?: Record<string, string[]> };
      message = problem.detail ?? Object.values(problem.errors ?? {})[0]?.[0] ?? problem.title ?? message;
      fields = problem.errors ?? {};
    } catch {
      // not JSON
    }
    throw new ApiError(response.status, message, fields);
  }
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}
