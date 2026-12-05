package com.haitnet

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import android.os.SystemClock
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import androidx.core.app.NotificationCompat

/** 常驻前台服务：监听 Wi-Fi 变化，自动完成 Portal 认证。 */
class NetService : Service() {

    companion object {
        private const val CHANNEL = "haitnet_guard"
        private const val NOTIF_ID = 1001
        const val CONNECT = "com.haitnet.CONNECT"
        const val REFRESH = "com.haitnet.REFRESH"
        const val RESUME = "com.haitnet.RESUME"
        internal const val REQUESTED_SSID = "com.haitnet.REQUESTED_SSID"
        internal data class State(val message: String, val link: CampusWifi.Link?)
        @Volatile internal var state: State? = null
            private set
        @Volatile internal var manualPending = false
            private set
    }

    private lateinit var wifi: CampusWifi
    private lateinit var prefs: Prefs
    private val handler = Handler(Looper.getMainLooper())
    private val ticker = Runnable { check() }
    private var checking = false
    private var manualUntil = 0L
    private var requestedSsid = ""
    private var retryAfter = 0L
    private var blocked: Pair<CampusWifi.Link, Account>? = null
    private var lastState: State? = null
    private var foreground = false
    private var wifiLocation = false
    private var taskRemoved = false

    override fun onCreate() {
        super.onCreate()
        prefs = Prefs(this)
        wifi = CampusWifi(this) { handler.post { schedule(350) } }
        createChannel()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val action = intent?.action
        val allowLocation = action == CONNECT || action == REFRESH || action == RESUME
        if (!foreground || (allowLocation && !wifiLocation)) {
            val wasLocation = wifiLocation
            startForegroundCompat("正在检查校园网", allowLocation)
            if (wifiLocation && !wasLocation) wifi.close()
            foreground = true
        }
        wifi.start()
        if (action == CONNECT) {
            manualUntil = SystemClock.elapsedRealtime() + 110_000L
            requestedSsid = intent.getStringExtra(REQUESTED_SSID).orEmpty()
            manualPending = true
            state = State("等待校园网 Wi-Fi", null)
        }
        if (action == CONNECT || action == REFRESH) {
            blocked = null
            retryAfter = 0
        }
        schedule(0)
        return if (prefs.serviceEnabled) START_STICKY else START_NOT_STICKY
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onTaskRemoved(rootIntent: Intent?) {
        taskRemoved = true
        prefs.stopGuard()
        stopSelf()
        super.onTaskRemoved(rootIntent)
    }

    override fun onDestroy() {
        foreground = false
        stopForeground(STOP_FOREGROUND_REMOVE)
        handler.removeCallbacksAndMessages(null)
        wifi.close()
        manualPending = false
        // 保留手动连接的最后结果，供界面显示。
        if (manualUntil != 0L) state = null
        super.onDestroy()
        if (taskRemoved) android.os.Process.killProcess(android.os.Process.myPid())
    }

    private fun schedule(delay: Long) {
        handler.removeCallbacks(ticker)
        handler.postDelayed(ticker, delay)
    }

    private fun check() {
        if (checking) return
        val manual = manualUntil != 0L
        if (manual && SystemClock.elapsedRealtime() >= manualUntil) {
            AppLog.warn("等待校园网连接超时，请检查 Wi-Fi、IP 和认证服务器状态")
            completeManual()
            return
        }
        if (!manual && (!prefs.serviceEnabled || !prefs.autoLogin)) {
            if (!prefs.serviceEnabled) stopSelf()
            else report("自动登录已关闭", null)
            return
        }

        val target = requestedSsid
        val link = wifi.current(prefs.ssidPrefix, target)
        if (link == null || link.ipv4.isEmpty()) {
            blocked = null
            report(if (link == null) "等待校园网 Wi-Fi" else "等待校园网 IP", link)
            schedule(if (manual) 1500 else 4000)
            return
        }

        val account = try { prefs.accounts().active } catch (_: Exception) { null }
        if (account == null || account.password.isBlank()) {
            report("请检查已保存的账号", link)
            if (manual) completeManual()
            else schedule(60_000)
            return
        }

        val timeToRetry = retryAfter - SystemClock.elapsedRealtime()
        if (timeToRetry > 0) {
            schedule(timeToRetry)
            return
        }
        val rejected = blocked == (link to account)
        if (!rejected) report("等待认证服务器", link)
        checking = true
        Thread {
            val result = try {
                val client = PortalClient(link.network, link.ipv4)
                if (rejected) {
                    if (client.probe()) PortalClient.Result(true, already = true, message = "已联网")
                    else PortalClient.Result(false, message = "请检查账号或打开认证页")
                } else {
                    client.login(account.username, account.password, account.operator, AppLog::info)
                }
            } catch (_: Exception) {
                PortalClient.Result(false, message = "等待校园网认证服务器", retryable = true)
            }
            handler.post {
                checking = false
                if (!foreground) return@post
                if (requestedSsid != target || wifi.current(prefs.ssidPrefix, requestedSsid) != link ||
                    runCatching { prefs.accounts().active }.getOrNull() != account || (!manual && manualPending)) {
                    schedule(0)
                    return@post
                }
                if (!result.retryable && !rejected) {
                    if (!result.ok) blocked = link to account
                    else blocked = null
                    if (!result.already) AppLog.info(result.message)
                }
                report(when {
                    result.already -> "已联网"
                    result.ok -> "已认证"
                    result.retryable -> "等待认证服务器"
                    else -> "请检查账号或打开认证页"
                }, link)
                if (manual && !result.retryable) {
                    completeManual()
                    return@post
                }
                val delay = if (result.retryable) 3500L else 60_000L
                retryAfter = if (result.retryable) SystemClock.elapsedRealtime() + delay else 0
                schedule(delay)
            }
        }.start()
    }

    private fun completeManual() {
        manualUntil = 0
        requestedSsid = ""
        manualPending = false
        if (prefs.serviceEnabled && prefs.autoLogin) schedule(60_000)
        else stopSelf()
    }

    private fun report(message: String, link: CampusWifi.Link?) {
        val current = State(message, link)
        if (current == lastState) return
        lastState = current
        state = current
        updateNotification(message)
        if (manualPending) AppLog.info(message)
    }

    // ------------------------------------------------------------ 通知

    private fun createChannel() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val ch = NotificationChannel(CHANNEL, "校园网守护", NotificationManager.IMPORTANCE_LOW)
            ch.description = "自动认证与掉线重连"
            ch.setShowBadge(false)
            (getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager)
                .createNotificationChannel(ch)
        }
    }

    private fun buildNotification(text: String): Notification {
        val pi = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        return NotificationCompat.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_notify)
            .setContentTitle("校园网助手")
            .setContentText(text)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .setContentIntent(pi)
            .build()
    }

    private fun startForegroundCompat(text: String, fromActivity: Boolean) {
        val n = buildNotification(text)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            val location = fromActivity && checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION) ==
                PackageManager.PERMISSION_GRANTED
            val type = if (location) ServiceInfo.FOREGROUND_SERVICE_TYPE_LOCATION
                else ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC
            try {
                startForeground(NOTIF_ID, n, type)
                wifiLocation = location
            } catch (e: SecurityException) {
                if (!location) throw e
                startForeground(NOTIF_ID, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
                wifiLocation = false
            }
        } else {
            startForeground(NOTIF_ID, n)
        }
    }

    @android.annotation.SuppressLint("NotificationPermission")
    private fun updateNotification(text: String) {
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) !=
            PackageManager.PERMISSION_GRANTED) return
        try {
            (getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager)
                .notify(NOTIF_ID, buildNotification(text))
        } catch (_: Exception) {
        }
    }
}
