// The urls are relative, so that they also work when the admin panel runs under a sub path (see the base element).

// Exchanges a single use sign in ticket for the authentication cookie, without navigating away.
export async function signIn(ticket: string): Promise<boolean> {
    const response = await fetch("auth/complete", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ ticket }),
        credentials: "same-origin",
        cache: "no-store",
    });
    return response.ok;
}

// Removes the authentication cookie, without navigating away.
export async function signOut(): Promise<boolean> {
    const response = await fetch("auth/logout", {
        method: "POST",
        credentials: "same-origin",
        cache: "no-store",
    });
    return response.ok;
}

// Puts back what was typed (or filled in by the browser) on the sign-in page before it became interactive.
export function restoreTyped(): void {
    const page = window as Window & { __hnTyped?: Record<string, string> | null };
    const typed = page.__hnTyped ?? {};
    page.__hnTyped = null;
    for (const [id, value] of Object.entries(typed)) {
        const input = document.getElementById(id);
        if (input instanceof HTMLInputElement && !input.value && value) {
            input.value = value;
            input.dispatchEvent(new Event("change", { bubbles: true }));
        }
    }
}
