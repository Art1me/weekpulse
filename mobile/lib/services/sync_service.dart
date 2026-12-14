import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:http/http.dart' as http;

import '../models/entities.dart';

class SyncException implements Exception {
  SyncException(this.message);
  final String message;

  @override
  String toString() => message;
}

class SessionExpiredException extends SyncException {
  SessionExpiredException([super.message = 'Сессия истекла — войдите снова.']);
}

class AuthResult {
  const AuthResult({required this.username, required this.token, required this.serverUrl});

  final String username;
  final String token;
  final String serverUrl;
}

class SyncService {
  SyncService({http.Client? client}) : _client = client ?? http.Client();

  final http.Client _client;
  static const Duration _timeout = Duration(seconds: 12);

  static String normalizeServerUrl(String raw) {
    var trimmed = raw.trim();
    while (trimmed.endsWith('/')) {
      trimmed = trimmed.substring(0, trimmed.length - 1);
    }
    if (trimmed.isEmpty) {
      throw SyncException('Укажите адрес сервера.');
    }
    final lower = trimmed.toLowerCase();
    if (!lower.startsWith('http://') && !lower.startsWith('https://')) {
      trimmed = 'http://$trimmed';
    }
    final uri = Uri.tryParse(trimmed);
    if (uri == null || !uri.hasScheme || uri.host.isEmpty) {
      throw SyncException('Некорректный URL сервера.');
    }
    return trimmed;
  }

  Future<AuthResult> register(String serverUrl, String username, String password) =>
      _authenticate('register', serverUrl, username, password);

  Future<AuthResult> login(String serverUrl, String username, String password) =>
      _authenticate('login', serverUrl, username, password);

  Future<AuthResult> _authenticate(
    String endpoint,
    String serverUrl,
    String username,
    String password,
  ) async {
    final baseUrl = normalizeServerUrl(serverUrl);
    final cleanUser = username.trim();
    if (cleanUser.length < 3) {
      throw SyncException('Логин должен содержать минимум 3 символа.');
    }
    if (password.length < 4) {
      throw SyncException('Пароль должен содержать минимум 4 символа.');
    }

    final uri = Uri.parse('$baseUrl/api/weekpulse/auth/$endpoint');
    final resp = await _send(() => _client.post(
          uri,
          headers: {'Content-Type': 'application/json'},
          body: jsonEncode({'username': cleanUser, 'password': password}),
        ));

    if (resp.statusCode == 409) {
      throw SyncException('Такой логин уже занят.');
    }
    if (resp.statusCode == 401) {
      throw SyncException('Неверный логин или пароль.');
    }
    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw SyncException(_extractErrorDetail(utf8.decode(resp.bodyBytes), resp.statusCode));
    }

    final json = jsonDecode(utf8.decode(resp.bodyBytes)) as Map<String, dynamic>;
    final token = json['token'] as String? ?? '';
    final user = json['username'] as String? ?? cleanUser;
    if (token.isEmpty) {
      throw SyncException('Сервер вернул пустой токен авторизации.');
    }
    return AuthResult(username: user, token: token, serverUrl: baseUrl);
  }

  Future<void> logout(SyncConfig cfg) async {
    if (!cfg.isSignedIn || cfg.serverUrl.trim().isEmpty) return;
    try {
      final baseUrl = normalizeServerUrl(cfg.serverUrl);
      await _client
          .post(
            Uri.parse('$baseUrl/api/weekpulse/auth/logout'),
            headers: {
              'Content-Type': 'application/json',
              'Authorization': 'Bearer ${cfg.token}',
            },
          )
          .timeout(const Duration(seconds: 5));
    } catch (_) {
      // Best-effort logout when phone is offline
    }
  }

  Future<SyncResponse> sync(SyncConfig cfg, SyncChanges pending) async {
    if (!cfg.isSignedIn) {
      throw SyncException('Аккаунт синхронизации не подключён.');
    }
    final baseUrl = normalizeServerUrl(cfg.serverUrl);
    final uri = Uri.parse('$baseUrl/api/weekpulse/sync');

    final resp = await _send(() => _client.post(
          uri,
          headers: {
            'Content-Type': 'application/json',
            'Authorization': 'Bearer ${cfg.token}',
          },
          body: jsonEncode({
            'since_ver': cfg.cursor,
            'changes': pending.toJson(),
          }),
        ));

    if (resp.statusCode == 401) {
      throw SessionExpiredException();
    }
    if (resp.statusCode < 200 || resp.statusCode >= 300) {
      throw SyncException(_extractErrorDetail(utf8.decode(resp.bodyBytes), resp.statusCode));
    }

    final decoded = jsonDecode(utf8.decode(resp.bodyBytes)) as Map<String, dynamic>;
    return SyncResponse.fromJson(decoded);
  }

  Future<http.Response> _send(Future<http.Response> Function() request) async {
    try {
      return await request().timeout(_timeout);
    } on TimeoutException {
      throw SyncException('Превышено время ожидания ответа от сервера.');
    } on SocketException catch (e) {
      throw SyncException('Сервер недоступен: ${e.message}');
    } on http.ClientException catch (e) {
      throw SyncException('Ошибка сети: ${e.message}');
    }
  }

  static String _extractErrorDetail(String body, int statusCode) {
    try {
      final map = jsonDecode(body);
      if (map is Map<String, dynamic> && map['detail'] is String) {
        final detail = (map['detail'] as String).trim();
        if (detail.isNotEmpty) {
          return 'Ошибка сервера ($statusCode): $detail';
        }
      }
    } catch (_) {
      // Ignore malformed error body
    }
    return 'Ошибка сервера HTTP $statusCode.';
  }
}
