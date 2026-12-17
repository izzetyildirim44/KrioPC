/**
 * evrakhane.com.tr sitesine tek satırla eklenebilen KrioPC Tanıtım Penceresi (Modal) bileşeni.
 * Kullanım (evrakhane.com.tr HTML içine):
 *   <script src="/kriopc/embed-widget.js"></script>
 */
(function () {
  if (window.__krioPcWidgetLoaded) return;
  window.__krioPcWidgetLoaded = true;

  const SCRIPT_SRC = (document.currentScript && document.currentScript.src) || "/kriopc/embed-widget.js";
  const BASE_URL = SCRIPT_SRC.substring(0, SCRIPT_SRC.lastIndexOf("/") + 1);

  const style = document.createElement("style");
  style.textContent = `
    .kriopc-fab {
      position: fixed; right: 22px; bottom: 22px; z-index: 99990;
      display: inline-flex; align-items: center; gap: 10px;
      padding: 12px 18px; border: 0; border-radius: 999px; cursor: pointer;
      background: linear-gradient(135deg, #0ea5e9, #0284c7); color: #fff;
      font: 700 14px/1 "Segoe UI", sans-serif;
      box-shadow: 0 12px 30px rgba(2, 132, 199, 0.35);
      transition: transform 0.15s ease;
    }
    .kriopc-fab:hover { transform: translateY(-2px); }
    .kriopc-fab img { width: 24px; height: 24px; border-radius: 6px; }
    .kriopc-modal-backdrop {
      position: fixed; inset: 0; z-index: 99999; display: none;
      align-items: center; justify-content: center; padding: 20px;
      background: rgba(15, 23, 42, 0.55); backdrop-filter: blur(6px);
    }
    .kriopc-modal-backdrop.open { display: flex; }
    .kriopc-modal-window {
      position: relative; width: min(1140px, 96vw); height: min(86vh, 820px);
      background: #fff; border-radius: 20px; overflow: hidden;
      box-shadow: 0 28px 70px rgba(15, 23, 42, 0.35);
    }
    .kriopc-modal-close {
      position: absolute; top: 14px; right: 14px; z-index: 5;
      width: 36px; height: 36px; border: 0; border-radius: 50%; cursor: pointer;
      background: rgba(15, 23, 42, 0.8); color: #fff; font-size: 20px; line-height: 1;
    }
    .kriopc-modal-frame { width: 100%; height: 100%; border: 0; }
  `;
  document.head.appendChild(style);

  const fab = document.createElement("button");
  fab.className = "kriopc-fab";
  fab.innerHTML = `<img src="${BASE_URL}assets/kriopc.png" alt="KrioPC" /><span>KrioPC • 7 Gün Ücretsiz</span>`;

  const backdrop = document.createElement("div");
  backdrop.className = "kriopc-modal-backdrop";
  backdrop.innerHTML = `
    <div class="kriopc-modal-window" role="dialog" aria-modal="true" aria-label="KrioPC">
      <button class="kriopc-modal-close" aria-label="Kapat">&times;</button>
      <iframe class="kriopc-modal-frame" src="${BASE_URL}index.html" title="KrioPC Tanıtım"></iframe>
    </div>
  `;

  fab.addEventListener("click", () => backdrop.classList.add("open"));
  backdrop.querySelector(".kriopc-modal-close").addEventListener("click", () => backdrop.classList.remove("open"));
  backdrop.addEventListener("click", (e) => {
    if (e.target === backdrop) backdrop.classList.remove("open");
  });

  document.body.appendChild(fab);
  document.body.appendChild(backdrop);
})();
