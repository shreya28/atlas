// Apply the saved theme before first paint to avoid a flash.
(function () {
  try {
    var t = localStorage.getItem("atlas.theme") || "system";
    var dark = t === "dark" || (t === "system" && matchMedia("(prefers-color-scheme: dark)").matches);
    if (dark) document.documentElement.classList.add("dark");
  } catch {}
})();
