window.studioScroll = {
    intoViewIfHidden(el) {
        if (!el || window.matchMedia("(min-width: 992px)").matches) {
            return;
        }

        const { top } = el.getBoundingClientRect();
        if (top >= 0 && top < window.innerHeight) {
            return;
        }

        const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
        el.scrollIntoView({ block: "start", behavior: reduceMotion ? "auto" : "smooth" });
    }
};
