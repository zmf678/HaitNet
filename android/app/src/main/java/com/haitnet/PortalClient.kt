package com.haitnet

import android.net.Network
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.Proxy
import org.json.JSONObject
import java.net.URL
import java.net.URLEncoder
import java.util.concurrent.ConcurrentHashMap
import java.util.regex.Pattern

/**
 * Dr.COM（城市热点）Portal 认证客户端，河南工学院适配。
 * 所有请求尽量绑定到传入的 Wi-Fi Network，避免未认证网络下流量走蜂窝。
 */
class PortalClient(private val network: Network, private val ip: String) {

    data class Result(
        val ok: Boolean,
        val already: Boolean = false,
        val message: String,
        val detail: String = "",
        val retryable: Boolean = false
    )

    private class Endpoint(var baseUrl: String, var acName: String, var userIp: String)
    private class Resp(val status: Int, val body: String, val location: String)

    private val cookies = ConcurrentHashMap<String, String>()

    companion object {
        private const val UA =
            "Mozilla/5.0 (Linux; Android 13) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Mobile Safari/537.36"
        private const val DEFAULT_AC = "HAIT-SR8808"
        const val PRIMARY = "http://211.69.15.10:6060"
        const val ENTRY = "http://1.1.1.1/"
        private const val PASSWORD_CHECK = "http://211.69.15.36:8080/ext/check-password/complexity"
        private val KNOWN_BASES = arrayOf(PRIMARY, "http://211.69.15.33:9999")

        fun directUrl(ip: String) = "$PRIMARY/portalReceiveAction.do?wlanuserip=$ip&wlanacname=$DEFAULT_AC"
    }

    // ------------------------------------------------------------ 探测

    fun probe() = request("GET", "http://connect.rom.miui.com/generate_204", null, null, false).status == 204

    // ------------------------------------------------------------ 登录

    fun login(username: String, password: String, op: Int, log: (String) -> Unit): Result {
        var quick = quickLogin(directUrl(ip), username, password, op, log, checkOnline = true)
        if (!quick.retryable) return quick
        val endpoints = discover(ip)

        val errors = ArrayList<String>()
        for (ep in endpoints) {
            log("认证服务器：${ep.baseUrl}（AC：${ep.acName}）")
            val pageUrl = "${ep.baseUrl}/portalReceiveAction.do?wlanuserip=" +
                    enc(ep.userIp) + "&wlanacname=" + enc(ep.acName)
            if (ep.baseUrl == PRIMARY) {
                if (pageUrl != directUrl(ip)) {
                    quick = quickLogin(pageUrl, username, password, op, log)
                    if (!quick.retryable) return quick
                }
                continue
            }
            val page = request("GET", pageUrl, null, pageUrl, false)
            if (page.status != 200 || page.body.isEmpty()) {
                errors.add("打开登录页失败（${ep.baseUrl}）")
                continue
            }

            val hidden = parseInputs(page.body)
            val wlanuserip = hidden["wlanuserip"] ?: ep.userIp
            val wlanacip = hidden["wlanacIp"] ?: ""
            val wlanacname = hidden["wlanacname"] ?: ep.acName
            log("登录页已加载（隐藏字段 ${hidden.size} 个）")

            for (strategy in 0..3) {
                val form = buildForm(wlanuserip, wlanacname, wlanacip, username, password, op, strategy, hidden)
                val resp = try {
                    request("POST", "${ep.baseUrl}/portalAuthAction.do", form, pageUrl, false)
                } catch (e: Exception) {
                    errors.add("提交失败：${e.message}")
                    break
                }

                val msg = interpret(resp)
                if (msg.first) {
                    val online = probe()
                    val text = if (online) "认证成功，网络已连通" else "认证请求已提交（网络稍后恢复）"
                    log("$text · ${strategyName(strategy)}")
                    return Result(true, false, text, msg.second)
                }
                log("尝试 ${strategyName(strategy)} 失败：${msg.second}")
                errors.add("${strategyName(strategy)}：${msg.second}")
                if (msg.second.contains("密码") || msg.second.contains("用户不存在"))
                    return Result(false, message = "认证失败：${msg.second}")
                if (resp.status == 0) break
            }
        }

        return if (errors.isEmpty()) quick else Result(false, message = "等待认证服务器",
            detail = errors.joinToString("\n"), retryable = true)
    }

    private fun quickLogin(pageUrl: String, user: String, password: String, op: Int,
                           log: (String) -> Unit, checkOnline: Boolean = false): Result {
        val query = URL(pageUrl).query
        val init = request("GET", "$PRIMARY/PortalJsonAction.do?$query&viewStatus=1", null, pageUrl, false).json()
        if (checkOnline && probe()) return Result(true, true, "当前已联网，无需认证")
        val form = init?.optJSONObject("portalForm")
        val server = init?.optJSONObject("serverForm")
        val settings = init?.optJSONObject("portalconfig")
        val ac = form?.optString("wlanacname").orEmpty()
        if (form?.optString("wlanuserip") != ip || ac.isEmpty() || server == null || settings == null) {
            return Result(false, message = "等待认证服务器返回本机的校园网会话", retryable = true)
        }
        if (init.optBoolean("authByRas") || init.optBoolean("dropMacAuth") ||
            settings.optInt("checkOnlineFlag") == 1 || settings.optString("listpasscode", "0") != "0") {
            return Result(false, message = "认证页要求额外验证，请打开认证页完成")
        }
        if (!user.matches(Regex("^[A-Za-z0-9._]+$"))) {
            return Result(false, message = "学号或账号含有不支持的字符")
        }

        log("认证服务器已响应，正在验证所选账号")
        val userid = user + if (op == 0) "@gxylocal" else suffixOf(op)
        val check = JSONObject().put("userId", userid).put("password", password)
            .put("requireSpecialChar", false).put("minLength", 8).put("maxLength", 200)
            .put("minCharTypeCount", 3).put("requireLowerCase", false)
            .put("requireUpperCase", false).put("requireDigit", false)
        val complexity = request("POST", PASSWORD_CHECK, null, pageUrl, false, check.toString()).json()
        if (complexity?.optInt("result") == 1 && complexity.optJSONObject("data")?.optBoolean("passed", true) == false) {
            return Result(false, message = "校园网要求修改密码，请打开认证页处理")
        }

        val args = linkedMapOf(
            "userid" to userid, "passwd" to password.replace(Regex("\\s+"), ""),
            "wlanuserip" to ip, "wlanacname" to ac, "wlanacIp" to server.optString("serverip"),
            "ssid" to form.optString("ssid"), "vlan" to form.optString("vlan"), "mac" to form.optString("mac"),
            "version" to server.optString("portalVer"), "portalpageid" to settings.optString("id"),
            "timestamp" to settings.optString("timestamp"), "uuid" to settings.optString("uuid"),
            "portaltype" to init.optString("portaltypeDefaultVal"), "hostname" to "", "bindCtrlId" to ""
        )
        val encoded = args.entries.joinToString("&") { enc(it.key) + "=" + enc(it.value) }
        val auth = request("GET", "$PRIMARY/quickauth.do?$encoded", null, pageUrl, false).json()
        val code = auth?.optString("code").orEmpty()
        if (code == "0") return Result(true, message = "校园网认证成功")
        if (code.isEmpty()) return Result(false, message = "认证结果未确认，请查看连接状态或打开认证页")
        val safeCode = code.takeIf { it.matches(Regex("^-?[0-9]{1,8}$")) } ?: "未知"
        return Result(false, message = "校园网拒绝认证（代码 $safeCode），请核对账号、密码和运营商")
    }

    private fun Resp.json(): JSONObject? {
        if (status != 200) return null
        return try { JSONObject(body) } catch (_: org.json.JSONException) { null }
    }

    // ------------------------------------------------------------ 端点发现

    private fun discover(ip: String): List<Endpoint> {
        val list = ArrayList<Endpoint>()
        val seen = HashSet<String>()
        val redirect = request("GET", ENTRY, null, null, false)
        addEndpoint(list, seen, redirect.location, ip)
        KNOWN_BASES.forEach { addEndpoint(list, seen, it, ip) }
        return list
    }

    private fun addEndpoint(list: ArrayList<Endpoint>, seen: HashSet<String>, url: String, fallbackIp: String) {
        try {
            val u = URL(url)
            val base = "${u.protocol}://${u.host}" + if (u.port == -1 || u.port == u.defaultPort) "" else ":${u.port}"
            if (base !in KNOWN_BASES || u.userInfo != null) return
            val ep = Endpoint(base, DEFAULT_AC, fallbackIp)
            parseQuery(u.query).let {
                it["wlanuserip"]?.let { v -> if (v != fallbackIp) return }
                it["wlanacname"]?.let { v -> if (v.isNotEmpty()) ep.acName = v }
            }
            if (seen.add(base)) list.add(ep)
        } catch (_: Exception) {
        }
    }

    // ------------------------------------------------------------ 表单

    private fun strategyName(s: Int) = when (s) {
        0 -> "账号后缀模式"
        1 -> "运营商代码模式"
        2 -> "lsp 参数模式"
        else -> "组合模式"
    }

    private fun suffixOf(op: Int) = when (op) {
        1 -> "@gxyyd"
        2 -> "@gxylt"
        3 -> "@gxydx"
        else -> ""
    }

    private fun radioOf(op: Int) = when (op) {
        1 -> "yd"
        2 -> "lt"
        3 -> "dx"
        else -> "xn"
    }

    private fun lspOf(op: Int) = when (op) {
        1 -> "2"
        2 -> "3"
        3 -> "1"
        else -> "0"
    }

    private fun buildForm(
        wlanuserip: String, wlanacname: String, wlanacip: String,
        username: String, password: String, op: Int, strategy: Int,
        hidden: Map<String, String>
    ): LinkedHashMap<String, String> {
        val suffix = suffixOf(op)
        val radio = radioOf(op)
        var userid = username
        var operatorValue = ""

        when (strategy) {
            0 -> { userid = username + suffix; operatorValue = suffix }
            1 -> { userid = username; operatorValue = radio }
            2 -> { userid = username; operatorValue = "" }
            else -> { userid = username; operatorValue = radio }
        }

        val f = LinkedHashMap<String, String>()
        for ((k, v) in hidden) {
            if (isNoise(k)) continue
            f[k] = v
        }

        f["wlanuserip"] = wlanuserip
        f["wlanacname"] = wlanacname
        if (wlanacip.isNotEmpty()) f["wlanacIp"] = wlanacip
        f["chal_id"] = hidden["chal_id"] ?: ""
        f["chal_vector"] = hidden["chal_vector"] ?: ""
        f["auth_type"] = "PAP"
        f["seq_id"] = hidden["seq_id"] ?: ""
        f["req_id"] = hidden["req_id"] ?: ""
        f["ssid"] = ""
        f["vlan"] = ""
        f["mac"] = ""
        f["message"] = ""
        f["bank_acct"] = ""
        f["isCookies"] = ""
        f["version"] = "0"
        f["authkey"] = "88----89"
        f["url"] = ""
        f["usertime"] = "0"
        f["listpasscode"] = "0"
        f["listgetpass"] = "0"
        f["getpasstype"] = "0"
        f["randstr"] = "7150"
        f["domain"] = ""
        f["isRadiusProxy"] = "true"
        f["usertype"] = "0"
        f["isHaveNotice"] = "0"
        f["times"] = "12"
        f["weizhi"] = "0"
        f["smsid"] = ""
        f["freeuser"] = ""
        f["freepasswd"] = ""
        f["listwxauth"] = "0"
        f["templatetype"] = "1"
        f["tname"] = "gxy_pc_portal"
        f["logintype"] = "0"
        f["act"] = ""
        f["is189"] = "false"
        f["terminalType"] = ""
        f["checkterminal"] = "true"
        f["portalpageid"] = "23"
        f["listfreeauth"] = "0"
        f["viewlogin"] = "1"
        f["userid"] = userid
        f["authGroupId"] = ""
        f["smsoperatorsflat"] = ""
        f["useridtemp"] = userid
        f["passwd"] = password
        f["operator"] = operatorValue

        if (strategy >= 2) {
            f["lsp"] = lspOf(op)
            if (strategy == 2) f["operator"] = ""
        }
        return f
    }

    private fun isNoise(name: String): Boolean {
        val n = name.lowercase()
        return n == "username" || n == "password" || n == "userid" || n == "passwd" ||
                n == "submit" || n == "reset" || n == "image" || n == "button"
    }

    // ------------------------------------------------------------ 结果判定

    private fun interpret(r: Resp): Pair<Boolean, String> {
        if (r.status == 0) return Pair(false, "连接认证服务器失败")
        val body = r.body
        val lower = body.lowercase()

        val msga = Pattern.compile("msga\\s*=\\s*'([^']*)'", Pattern.CASE_INSENSITIVE).matcher(body)
        if (msga.find()) {
            val m = msga.group(1)?.trim().orEmpty()
            if (m.isNotEmpty() && !m.contains("成功")) return Pair(false, when {
                m.contains("密码") -> "账号或密码错误"
                m.contains("用户不存在") -> "用户不存在"
                else -> "认证失败，请查看认证页"
            })
        }

        val bad = arrayOf("密码错误", "账号或密码", "用户不存在", "认证失败", "登录失败", "已欠费",
            "账号已停用", "不在认证范围", "验证码错误")
        for (w in bad) if (body.contains(w)) return Pair(false, w)

        if (lower.contains("loginout") || lower.contains("logout") || body.contains("认证成功") ||
            body.contains("注销")
        ) return Pair(true, "已通过认证")

        if (body.trimStart().startsWith("{")) {
            val m = Pattern.compile("\"(?:code|result|error)\"\\s*:\\s*\"?(-?\\d+)\"?")
                .matcher(body)
            if (m.find()) {
                val c = m.group(1)?.toIntOrNull() ?: -99
                if (c == 0) return Pair(true, "接口返回成功")
                return Pair(false, "接口返回 code=$c")
            }
        }

        return Pair(false, "无法识别的返回（HTTP ${r.status}）")
    }

    // ------------------------------------------------------------ HTTP

    private fun request(
        method: String, url: String,
        form: Map<String, String>?, referer: String?, allowRedirect: Boolean, jsonBody: String? = null
    ): Resp {
        var conn: HttpURLConnection? = null
        return try {
            val u = URL(url)
            conn = network.openConnection(u, Proxy.NO_PROXY) as HttpURLConnection
            conn.requestMethod = method
            conn.connectTimeout = 2000
            conn.readTimeout = 2000
            conn.instanceFollowRedirects = allowRedirect
            conn.useCaches = false
            conn.setRequestProperty("User-Agent", UA)
            conn.setRequestProperty(
                "Accept",
                "text/html,application/xhtml+xml,application/json;q=0.9,*/*;q=0.8"
            )
            if (!referer.isNullOrEmpty()) conn.setRequestProperty("Referer", referer)
            val cookie = cookies[u.host]
            if (!cookie.isNullOrEmpty()) conn.setRequestProperty("Cookie", cookie)

            if (method == "POST" && (form != null || jsonBody != null)) {
                val body = jsonBody ?: form.orEmpty().entries.joinToString("&") {
                    enc(it.key) + "=" + enc(it.value)
                }
                val bytes = body.toByteArray(Charsets.UTF_8)
                conn.doOutput = true
                conn.setRequestProperty("Content-Type", if (jsonBody == null) "application/x-www-form-urlencoded" else "application/json")
                conn.setFixedLengthStreamingMode(bytes.size)
                conn.outputStream.use { it.write(bytes) }
            }

            val status = conn.responseCode
            val location = conn.getHeaderField("Location") ?: ""
            saveCookie(u.host, conn)
            val text = readBody(conn)
            Resp(status, text, location)
        } catch (e: Exception) {
            Resp(0, "", "")
        } finally {
            conn?.disconnect()
        }
    }

    private fun saveCookie(host: String, conn: HttpURLConnection) {
        val set = conn.headerFields["Set-Cookie"] ?: return
        val parts = ArrayList<String>()
        for (c in set) {
            val v = c.substringBefore(';').trim()
            if (v.isNotEmpty()) parts.add(v)
        }
        if (parts.isNotEmpty()) cookies[host] = parts.joinToString("; ")
    }

    private fun readBody(conn: HttpURLConnection): String {
        val stream = try {
            conn.inputStream
        } catch (e: Exception) {
            conn.errorStream
        } ?: return ""
        return try {
            val out = ByteArrayOutputStream()
            val buf = ByteArray(8192)
            while (true) {
                val n = stream.read(buf)
                if (n <= 0) break
                out.write(buf, 0, n)
            }
            stream.close()
            val bytes = out.toByteArray()
            val ct = conn.contentType ?: ""
            val enc = Regex("charset=([\\w\\-]+)", RegexOption.IGNORE_CASE).find(ct)?.groupValues?.get(1)
            try {
                java.nio.charset.Charset.forName(enc ?: "UTF-8").decode(java.nio.ByteBuffer.wrap(bytes)).toString()
            } catch (e: Exception) {
                String(bytes, Charsets.UTF_8)
            }
        } catch (e: Exception) {
            ""
        }
    }

    // ------------------------------------------------------------ 工具

    private fun parseInputs(html: String): Map<String, String> {
        val map = HashMap<String, String>()
        val m = Pattern.compile("<input\\b[^>]*>", Pattern.CASE_INSENSITIVE).matcher(html)
        while (m.find()) {
            val tag = m.group()
            val name = attr(tag, "name") ?: continue
            map[name] = attr(tag, "value") ?: ""
        }
        return map
    }

    private fun attr(tag: String, name: String): String? {
        val p = Pattern.compile(
            name + "\\s*=\\s*(\"([^\"]*)\"|'([^']*)'|([^\\s>]+))",
            Pattern.CASE_INSENSITIVE
        )
        val m = p.matcher(tag)
        if (!m.find()) return null
        return m.group(2) ?: m.group(3) ?: m.group(4) ?: ""
    }

    private fun parseQuery(q: String?): Map<String, String> {
        if (q.isNullOrEmpty()) return emptyMap()
        val map = HashMap<String, String>()
        for (part in q.trimStart('?').split("&")) {
            if (part.isEmpty()) continue
            val i = part.indexOf('=')
            if (i < 0) map[dec(part)] = "" else map[dec(part.substring(0, i))] = dec(part.substring(i + 1))
        }
        return map
    }

    private fun enc(s: String) = URLEncoder.encode(s, "UTF-8")
    private fun dec(s: String) = java.net.URLDecoder.decode(s, "UTF-8")

}
