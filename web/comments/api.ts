// サーバー (src/Doany/Comments/CommentApi.cs) とのやりとりと、その形。同じオリジンなので fetch するだけ

export type Status = "approved" | "pending" | "deleted";
export type Sort = "newest" | "oldest" | "popular";
export type Tab = "recent" | "replies" | "mine" | "pending" | "search";

export interface Comment {
  id: number;
  parent_id: number | null;
  root_id: number | null;
  page: { key: string; title: string; url: string };
  name: string;
  avatar: string | null;
  website: string | null;
  body_html: string;
  body_md: string;
  status: Status;
  likes: number;
  liked: boolean;
  is_admin: boolean;
  is_mine: boolean;
  can_edit: boolean;
  edited: boolean;
  reply_to: string | null;
  created_at: string;
  updated_at: string;
}

export interface List {
  comments: Comment[];
  total: number;
  count: number;
  /** ログインしている管理者の名前 (していなければ null) */
  admin_name: string | null;
}

export interface Feed {
  comments: Comment[];
  next_before: number | null;
}

export class ApiError extends Error {
  constructor(
    public status: number,
    public code: string,
    message: string,
  ) {
    super(message);
  }
}

export class Api {
  constructor(private visitor: string) {}

  async req<T>(method: string, path: string, data?: unknown): Promise<T> {
    const headers: Record<string, string> = { "x-visitor": this.visitor };
    if (data !== undefined) headers["content-type"] = "application/json";
    let res: Response;
    try {
      res = await fetch(`/api/comments${path}`, {
        method,
        headers,
        body: data === undefined ? undefined : JSON.stringify(data),
      });
    } catch (e) {
      throw new ApiError(0, "network", String(e));
    }
    const body = await res.json().catch(() => null);
    if (!res.ok)
      throw new ApiError(
        res.status,
        body?.error ?? "error",
        body?.message ?? res.statusText,
      );
    return body as T;
  }

  get<T>(path: string) {
    return this.req<T>("GET", path);
  }
  post<T>(path: string, data: unknown) {
    return this.req<T>("POST", path, data);
  }
  patch<T>(path: string, data: unknown) {
    return this.req<T>("PATCH", path, data);
  }
  put<T>(path: string, data: unknown) {
    return this.req<T>("PUT", path, data);
  }
  delete<T>(path: string) {
    return this.req<T>("DELETE", path);
  }
}
