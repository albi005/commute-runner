window.commuteGeo = {
    watchId: null,
    start(dotNetRef) {
        if (!navigator.geolocation) {
            dotNetRef.invokeMethodAsync('OnGeoError', 'Geolocation is not supported by this browser.');
            return;
        }
        this.stop();
        this.watchId = navigator.geolocation.watchPosition(
            (pos) => {
                dotNetRef.invokeMethodAsync(
                    'OnGeoPosition',
                    pos.coords.latitude,
                    pos.coords.longitude,
                    pos.coords.accuracy || 0
                );
            },
            (err) => {
                dotNetRef.invokeMethodAsync('OnGeoError', err.message || 'Location permission denied.');
            },
            { enableHighAccuracy: true, maximumAge: 5000, timeout: 10000 }
        );
    },
    stop() {
        if (this.watchId !== null && navigator.geolocation) {
            navigator.geolocation.clearWatch(this.watchId);
            this.watchId = null;
        }
    }
};
