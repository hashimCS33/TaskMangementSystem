(function () {
  "use strict";

  // 1. Mobile & Tablet Off-Canvas Drawer (Esc + focus return)
  const sidebar = document.getElementById("app-sidebar");
  const backdrop = document.getElementById("drawer-backdrop");
  const openDrawerBtn = document.getElementById("open-drawer-btn");
  const closeDrawerBtn = document.getElementById("close-drawer-btn");

  function openDrawer() {
    if (!sidebar || !backdrop) return;
    sidebar.classList.add("is-open");
    backdrop.classList.add("is-open");
    if (openDrawerBtn) openDrawerBtn.setAttribute("aria-expanded", "true");
    if (closeDrawerBtn) requestAnimationFrame(function () { closeDrawerBtn.focus(); });
  }

  function closeDrawer(restoreFocus) {
    if (!sidebar || !backdrop) return;
    sidebar.classList.remove("is-open");
    backdrop.classList.remove("is-open");
    if (openDrawerBtn) {
      openDrawerBtn.setAttribute("aria-expanded", "false");
      if (restoreFocus) openDrawerBtn.focus();
    }
  }

  if (openDrawerBtn) openDrawerBtn.addEventListener("click", openDrawer);
  if (closeDrawerBtn) closeDrawerBtn.addEventListener("click", function () { closeDrawer(true); });
  if (backdrop) backdrop.addEventListener("click", function () { closeDrawer(true); });
  document.addEventListener("keydown", function (e) {
    if (e.key === "Escape" && sidebar && sidebar.classList.contains("is-open")) {
      closeDrawer(true);
    }
  });

  // 2. Native <dialog> Delete Task Confirmation (Esc + focus return)
  const deleteDialog = document.getElementById("delete-dialog");
  const deleteTitleEl = document.getElementById("delete-dialog-title");
  const deleteQuoteEl = document.getElementById("delete-dialog-quote");
  const cancelDeleteBtn = document.getElementById("cancel-delete-btn");
  const deleteIdInput = document.getElementById("delete-task-id-input");
  let lastTrigger = null;

  function closeDeleteDialog(restoreFocus) {
    if (deleteDialog && deleteDialog.open) deleteDialog.close();
    if (restoreFocus && lastTrigger && document.contains(lastTrigger)) {
      lastTrigger.focus();
    }
  }

  document.addEventListener("click", function (e) {
    const delBtn = e.target.closest("[data-delete-id]");
    if (!delBtn || !deleteDialog) return;
    const taskCode = delBtn.getAttribute("data-delete-id") || "";
    const taskTitle = delBtn.getAttribute("data-delete-title") || "";
    lastTrigger = delBtn;
    if (deleteIdInput) deleteIdInput.value = taskCode;
    if (deleteTitleEl) deleteTitleEl.textContent = "Delete Task " + taskCode + "?";
    if (deleteQuoteEl) deleteQuoteEl.textContent = taskTitle;
    if (typeof deleteDialog.showModal === "function") {
      deleteDialog.showModal();
      if (cancelDeleteBtn) cancelDeleteBtn.focus();
    }
  });

  if (cancelDeleteBtn) cancelDeleteBtn.addEventListener("click", function () { closeDeleteDialog(true); });
  if (deleteDialog) {
    deleteDialog.addEventListener("cancel", function (e) {
      e.preventDefault();
      closeDeleteDialog(true);
    });
    deleteDialog.addEventListener("click", function (e) {
      if (e.target === deleteDialog) closeDeleteDialog(true);
    });
  }

  // 3. Auto-submit filter/role selects
  document.querySelectorAll('select[data-auto-submit="true"]').forEach(function (sel) {
    sel.addEventListener("change", function () {
      if (sel.form) sel.form.submit();
    });
  });

  // 4. Show / Hide Password toggle
  document.querySelectorAll("[data-toggle-password]").forEach(function (btn) {
    btn.addEventListener("click", function () {
      const target = document.getElementById(btn.getAttribute("data-toggle-password"));
      if (!target) return;
      const showing = target.type === "text";
      target.type = showing ? "password" : "text";
      btn.textContent = showing ? "Show" : "Hide";
    });
  });

  // 5. Live character counters
  document.querySelectorAll("[data-counter-target]").forEach(function (el) {
    const counter = document.getElementById(el.getAttribute("data-counter-target"));
    const max = el.getAttribute("data-counter-max") || "";
    if (!counter) return;
    el.addEventListener("input", function () {
      counter.textContent = el.value.length + " / " + max;
    });
  });

  // 6. Live Register password rule checklist (distinct ✓ / ✕ icons)
  const regPwd = document.getElementById("reg-password");
  if (regPwd) {
    regPwd.addEventListener("input", function () {
      const val = regPwd.value;
      const checks = {
        len: val.length >= 8,
        upper: /[A-Z]/.test(val),
        lower: /[a-z]/.test(val),
        digit: /[0-9]/.test(val)
      };
      Object.keys(checks).forEach(function (k) {
        const li = document.querySelector('[data-pwd-rule="' + k + '"]');
        if (!li) return;
        const ok = checks[k];
        const icon = li.querySelector("span");
        if (icon) icon.textContent = ok ? "✓" : "✕";
        li.classList.toggle("text-emerald-text", ok);
        li.classList.toggle("text-text-secondary", !ok);
        li.classList.remove("text-crimson-text");
      });
    });
  }
})();
