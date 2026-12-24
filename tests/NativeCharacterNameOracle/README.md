# 原版角色名 GB18030 有限合成 oracle

本项目只调用现有 C5/C684 同源私有方法 `GameServer.TryDecodeClientName`（反射精确签名），实际 .NET10 `Encoding.GetEncoding(54936)` 和实际原生 `StringComparison.OrdinalIgnoreCase` 比较。1..12 字节严格往返，不能是纯空白、不能含控制字符，不trim、不按ASCII封闭，也不做Unicode归一化。按本版确定的边界断言；平台／映射敏感字节及Unicode比较对只记实际值，不猜大小写折叠或歧义映射。

`dotnet run --project tests/NativeCharacterNameOracle -c Release`

输出一条 `CN100_NAME_ORACLE_JSON` 加版本化JSON，含实际运行时、编码及fallback类型、每个合成byte segment的hex/accept/decodedScalars/reencodedHex/byteRoundtrip和比较对的实际ordinalIgnoreCase（另标记对应输入能否以本版角色名精确往返）。不访问、创建账户或真实名字，不连接DB/网络，不运行真实客户端，不改生产。本有限样本用于Rust测试对照，不能据此声称全GB18030映射或完整Unicode大小写等价。
