window.studioTheme = {
    get() {
        return document.documentElement.dataset.theme === "dark" ? "dark" : "light";
    },

    set(theme) {
        if (!["light", "dark"].includes(theme)) {
            throw new RangeError("Invalid Studio theme.");
        }

        document.cookie = "studio-theme=" + theme + "; Path=/; SameSite=Lax; Max-Age=31536000";
        document.documentElement.dataset.theme = theme;
    }
};
