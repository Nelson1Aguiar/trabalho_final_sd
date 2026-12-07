(() => {
  const key = "fila-digital.theme";
  const system = window.matchMedia("(prefers-color-scheme: dark)");
  const root = document.documentElement;
  function preference() {
    try { return localStorage.getItem(key); } catch { return null; }
  }
  function apply(saved) {
    const dark = saved === "dark" || (saved !== "light" && system.matches);
    root.dataset.theme = dark ? "dark" : "light";
    document.getElementById("theme")?.setAttribute("aria-checked", String(dark));
    document.querySelector('meta[name="theme-color"]').content = dark ? "#05231f" : "#faf8f4";
  }
  apply(preference());
  system.addEventListener("change", () => apply(preference()));
  window.addEventListener("storage", (event) => {
    if (event.key === key || event.key === null) apply(preference());
  });
  document.addEventListener("DOMContentLoaded", () => {
    apply(preference());
    document.getElementById("theme").addEventListener("click", () => {
      const next = root.dataset.theme === "dark" ? "light" : "dark";
      try { localStorage.setItem(key, next); } catch {}
      apply(next);
    });
  });
})();
