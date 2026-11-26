importScripts('https://www.gstatic.com/firebasejs/10.9.0/firebase-app-compat.js');
importScripts('https://www.gstatic.com/firebasejs/10.9.0/firebase-messaging-compat.js');

// We don't have access to process.env or import.meta.env in the service worker directly
// unless we use a bundler or inject it. A common hack is to rely on URL params or 
// just place placeholders and expect a build step. Since this is Vite, 
// a simple approach for now is to inject config manually or fetch it.
// For the sake of this implementation, we will expect the config to be set by the client.

// However, FCM background push requires the config directly here.
const firebaseConfig = {
    // The user must fill these in production or use a build step to inject them
    apiKey: "YOUR_API_KEY",
    authDomain: "YOUR_AUTH_DOMAIN",
    projectId: "YOUR_PROJECT_ID",
    storageBucket: "YOUR_STORAGE_BUCKET",
    messagingSenderId: "YOUR_MESSAGING_SENDER_ID",
    appId: "YOUR_APP_ID"
};

firebase.initializeApp(firebaseConfig);

const messaging = firebase.messaging();

messaging.onBackgroundMessage((payload) => {
    console.log('[firebase-messaging-sw.js] Received background message ', payload);
    const notificationTitle = payload.notification?.title || 'New Notification';
    const notificationOptions = {
        body: payload.notification?.body,
        icon: '/logo.png', // Fallback icon
        data: payload.data
    };

    self.registration.showNotification(notificationTitle, notificationOptions);
});
