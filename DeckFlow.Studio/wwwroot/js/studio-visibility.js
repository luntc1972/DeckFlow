(() => {
    let registration;

    function reportVisibility() {
        const current = registration;
        if (current.retryTimer !== undefined) {
            return;
        }

        const report = current.reference.invokeMethodAsync("OnTabVisibilityChanged", document.hidden);
        current.latestReport = report;
        void report.catch(() => {
            if (registration !== current || current.latestReport !== report) {
                return;
            }

            // A disconnected page still needs the current visibility after reconnecting.
            current.retryTimer = window.setTimeout(() => {
                current.retryTimer = undefined;
                reportVisibility();
            }, 3000);
        });
    }

    window.studioVisibility = {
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
