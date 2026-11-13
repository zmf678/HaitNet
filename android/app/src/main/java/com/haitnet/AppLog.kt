package com.haitnet

import android.content.Context
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** 应用内日志：内存环形缓冲 + 文件 + 界面监听。 */
object AppLog {
    private val buffer = ArrayDeque<String>()
    private val fmt = SimpleDateFormat("HH:mm:ss", Locale.CHINA)
    @Volatile
    var listener: ((String) -> Unit)? = null

    fun info(msg: String) = add("信息", msg)
    fun warn(msg: String) = add("警告", msg)
    fun error(msg: String) = add("错误", msg)

    private fun add(level: String, msg: String) {
        val line = synchronized(buffer) {
            val line = "[${fmt.format(Date())}] [$level] $msg"
            buffer.addLast(line)
            while (buffer.size > 300) buffer.removeFirst()
            line
        }
        listener?.invoke(line)
    }

    fun snapshot(): List<String> = synchronized(buffer) { buffer.toList() }

    fun writeToFile(ctx: Context) {
        try {
            val dir = File(ctx.filesDir, "logs").apply { mkdirs() }
            val file = File(dir, "haitnet.log")
            file.appendText(snapshot().joinToString("\n") + "\n")
        } catch (_: Exception) {
        }
    }
}
