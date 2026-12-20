let lastPortalSnapshot;
window.crewhopStorage = {
  // Keep the last snapshot read by this tab. If another tab saved in the
  // meantime, report a conflict instead of replacing its changes.
  get(key) {
    const value = localStorage.getItem(key);
    if (key === "crewhop.portal.data.v3") lastPortalSnapshot = value;
    return value;
  },

  set(key, value) {
    if (key !== "crewhop.portal.data.v3") return localStorage.setItem(key, value);

    const save = () => {
      if (localStorage.getItem(key) !== lastPortalSnapshot) {
        throw new Error("Another tab changed the portal data. Reload before saving.");
      }
      // A failed write leaves both the page and its comparison snapshot unchanged.
      localStorage.setItem(key, value);
      lastPortalSnapshot = value;
    };

    // A queued tab can still see its old localStorage value just after the
    // previous writer releases the lock. Reject overlapping saves instead.
    if (!navigator.locks) return save();
    return navigator.locks.request(key, { ifAvailable: true }, async lock => {
      if (!lock) throw new Error("Another tab is saving. Reload before trying again.");
      save();
      // Let the browser dispatch storage events before a new writer can take the lock.
      await new Promise(resolve => setTimeout(resolve, 0));
    });
  },

  remove(key) {
    localStorage.removeItem(key);
  },

  watchSession(key, expected) {
    // Storage events reach the other tabs. A page restored from browser history
    // may have missed the event while frozen, so check it on pageshow as well.
    const check = () => {
      if (localStorage.getItem(key) !== expected) location.replace(document.baseURI);
    };
    window.addEventListener("storage", event => {
      if (event.key === key || event.key === null) check();
    });
    window.addEventListener("pageshow", check);
    document.addEventListener("visibilitychange", () => {
      if (!document.hidden) check();
    });
    check();
  }
};

window.crewhopUi = {
  showConfirmation(dialog) {
    // Use the browser's focus handling. Escape must also clear Blazor's open flag.
    dialog.oncancel = event => {
      event.preventDefault();
      dialog.querySelector("[autofocus]").click();
    };
    dialog.showModal();
  },

  closeConfirmation(dialog) {
    dialog.close();
  },

  focusMenu(sidebar) {
    // The navigation links are before the Menu button in the tab order.
    const first = sidebar.querySelector("a");
    const last = sidebar.querySelector("button");
    first.focus();
    sidebar.onkeydown = event => {
      if (event.key !== "Tab" || !document.querySelector(".nav-backdrop")?.offsetWidth) return;
      if (event.shiftKey && event.target === first || !event.shiftKey && event.target === last) {
        event.preventDefault();
        (event.shiftKey ? last : first).focus();
      }
    };
  }
};

window.crewhopImage = {
  async fromStream(streamRef, contentType) {
    const blob = new Blob([await streamRef.arrayBuffer()], { type: contentType });
    const bitmap = await createImageBitmap(blob);
    try {
      // Bound both dimensions so a portrait photo also fits in local storage.
      const scale = Math.min(1, 1200 / Math.max(bitmap.width, bitmap.height));
      const canvas = document.createElement("canvas");
      canvas.width = Math.max(1, Math.round(bitmap.width * scale));
      canvas.height = Math.max(1, Math.round(bitmap.height * scale));
      // JPEG has no transparency. Use white behind transparent PNGs.
      const context = canvas.getContext("2d");
      context.fillStyle = "white";
      context.fillRect(0, 0, canvas.width, canvas.height);
      context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
      return canvas.toDataURL("image/jpeg", 0.82);
    } finally {
      bitmap.close();
    }
  }
};
