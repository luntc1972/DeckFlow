(() => {
    let registration;

    function reportVisibility() {
        void registration.reference.invokeMethodAsync("OnTabVisibilityChanged", document.hidden)
            .catch(() => {});
    }

    window.studioVisibility = {
        watch(id, reference) {
            if (!registration) {
                document.addEventListener("visibilitychange", reportVisibility);
            }

            registration = { id, reference };
            reportVisibility();
        },

        unwatch(id) {
            if (registration && registration.id === id) {
                document.removeEventListener("visibilitychange", reportVisibility);
                registration = undefined;
            }
        }
    };
})();
