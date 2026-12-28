(() => {
    let registration;

    function reportVisibility() {
        const current = registration;
        if (current.retryTimer !== undefined) {
            return;
        }

        const hidden = document.hidden;
        const attempt = {};
        current.latestAttempt = attempt;
        void current.reference.invokeMethodAsync("OnTabVisibilityChanged", hidden).then(() => {
            if (registration !== current || current.latestAttempt !== attempt || document.hidden !== hidden) {
                return;
            }

            current.latestAttempt = undefined;
            window.clearTimeout(current.retryTimer);
            current.retryTimer = undefined;
        }, () => {});

        // Blazor can leave the invocation pending when the connection is down.
        void Promise.resolve().then(() => {
            if (registration !== current || current.latestAttempt !== attempt) {
                return;
            }

            current.retryTimer = window.setTimeout(() => {
                current.retryTimer = undefined;
                reportVisibility();
            }, 3000);
        });
    }

    window.studioVisibility = {
        focusRow(id) {
            document.getElementById(id)?.focus({ preventScroll: false });
        },

        watch(id, reference) {
            if (!registration) {
                document.addEventListener("visibilitychange", reportVisibility);
            } else {
                window.clearTimeout(registration.retryTimer);
            }

            registration = { id, reference };
            reportVisibility();
        },

        unwatch(id) {
            if (registration && registration.id === id) {
                window.clearTimeout(registration.retryTimer);
                document.removeEventListener("visibilitychange", reportVisibility);
                registration = undefined;
            }
        }
    };
})();
