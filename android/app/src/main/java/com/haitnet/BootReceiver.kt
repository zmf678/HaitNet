package com.haitnet

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.os.Build

class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val action = intent.action ?: return
        if (action != Intent.ACTION_BOOT_COMPLETED && action != Intent.ACTION_MY_PACKAGE_REPLACED) return

        val prefs = Prefs(context)
        if (!prefs.serviceEnabled || !prefs.autoLogin ||
            runCatching { prefs.accounts().active?.password.isNullOrBlank() }.getOrDefault(true)) return

        val i = Intent(context, NetService::class.java)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) context.startForegroundService(i)
        else context.startService(i)
        AppLog.info("开机自启：守护服务已拉起")
    }
}
