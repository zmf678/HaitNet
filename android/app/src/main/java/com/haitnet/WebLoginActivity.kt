package com.haitnet

import android.app.Activity
import android.content.Context
import android.graphics.Color
import android.net.Uri
import android.net.ConnectivityManager
import android.os.Bundle
import android.view.ViewGroup
import android.webkit.WebView
import android.webkit.WebViewClient
import android.webkit.WebChromeClient
import org.json.JSONObject
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView

/** 在已识别的校园网 Wi-Fi 上打开学校的认证页。 */
class WebLoginActivity : Activity() {

    private lateinit var web: WebView
    private lateinit var cm: ConnectivityManager
    private var bound = false
    private lateinit var wifi: CampusWifi
    private var previous: android.net.Network? = null
    private var entry = ""
    private var filled = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        cm = getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager

        wifi = CampusWifi(this) {}
        val prefs = Prefs(this)
        val link = wifi.current(prefs.ssidPrefix)
        if (link == null || link.ipv4.isEmpty()) {
            finish()
            return
        }
        previous = cm.boundNetworkForProcess
        bound = cm.bindProcessToNetwork(link.network)
        if (!bound) {
            finish()
            return
        }
        entry = PortalClient.directUrl(link.ipv4)

        val root = LinearLayout(this)
        root.orientation = LinearLayout.VERTICAL

        val bar = LinearLayout(this)
        bar.orientation = LinearLayout.HORIZONTAL
        bar.setBackgroundColor(Color.parseColor("#1E293B"))
        bar.setPadding(16, 12, 16, 12)
        root.addView(bar, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))

        val title = TextView(this)
        title.text = "校园网认证页"
        title.setTextColor(Color.WHITE)
        title.textSize = 15f
        bar.addView(title, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))

        val reload = Button(this)
        reload.text = "重新加载"
        reload.textSize = 12f
        reload.setOnClickListener {
            filled = false
            web.loadUrl(entry)
        }
        bar.addView(reload)

        val close = Button(this)
        close.text = "关闭"
        close.textSize = 12f
        close.setOnClickListener { finish() }
        bar.addView(close)

        web = WebView(this)
        web.settings.javaScriptEnabled = true
        web.settings.domStorageEnabled = true
        web.settings.useWideViewPort = true
        web.settings.loadWithOverviewMode = true
        web.setBackgroundColor(Color.WHITE)
        web.settings.allowFileAccess = false
        web.settings.allowContentAccess = false
        web.webChromeClient = WebChromeClient()
        web.webViewClient = object : WebViewClient() {
            override fun onPageFinished(view: WebView?, url: String?) {
                if (!filled && url != null && isPortal(Uri.parse(url))) inject(view)
            }
        }
        root.addView(web, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))

        setContentView(root)
        web.loadUrl(entry)
        AppLog.info("已打开内置认证页")
    }

    private fun isPortal(uri: Uri) = uri.scheme == "http" && uri.host == "211.69.15.10" &&
        uri.port == 6060 && uri.path == "/portalReceiveAction.do"

    private fun inject(view: WebView?) {
        if (view == null) return
        val account = runCatching { Prefs(this).accounts().active }.getOrNull() ?: return
        if (account.password.isEmpty()) return
        val radio = when (account.operator) {
            1 -> "yd"
            2 -> "lt"
            3 -> "dx"
            else -> "local"
        }
        val user = JSONObject.quote(account.username)
        val password = JSONObject.quote(account.password)
        val js = """
            (function () {
                if (location.origin !== '${PortalClient.PRIMARY}' || location.pathname !== '/portalReceiveAction.do') return false;
                var user = document.querySelector('#userName');
                var password = document.querySelector('#password');
                var operator = document.querySelector('input[name=operator][value="$radio"]');
                if (!user || !password || !operator) return false;
                user.value = $user;
                password.value = $password;
                if (!operator.checked) operator.click();
                return true;
            })();
        """.trimIndent()
        view.evaluateJavascript(js) { result -> if (result == "true") filled = true }
    }

    override fun onDestroy() {
        try {
            if (bound) cm.bindProcessToNetwork(previous)
        } catch (_: Exception) {
        }
        try {
            if (::web.isInitialized) web.destroy()
        } catch (_: Exception) {
        }
        super.onDestroy()
    }
}
