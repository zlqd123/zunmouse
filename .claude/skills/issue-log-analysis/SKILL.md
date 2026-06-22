name: issue-log-analysis
description: 分析 zlqd123/zunmouse 仓库的 Issue，自动读取 Issue 正文和评论，结合代码判断根因并给出修复建议。

# Issue Log Analysis

## Scope

- 仅用于仓库 `https://github.com/zlqd123/zunmouse`。
- 输入可以是完整 Issue URL，或 `#1234` 形式的 Issue 编号。
- 只分析公开 Issue 中可直接访问的附件。

## Workflow

1.  **规范化输入**：`#1234` 视为 `https://github.com/zlqd123/zunmouse/issues/1234`。
2.  **获取 Issue 内容**：读取正文和评论，提取版本、平台、复现步骤、用户现象。
3.  **检查附件**：查看是否有截图、录屏或日志文件。
4.  **代码关联**：根据 Issue 描述，在仓库代码中定位相关文件和函数。
5.  **输出结论**：给出根因判断和修复建议。

## Output Format

## Issue 概要
- issue: `#1234`
- 版本/环境:
- 用户现象:

## 关键证据
- Issue 正文/评论:
- 代码依据:

## 根因判断
- 直接结论:
- 证据链:

## 给用户的建议
- 用户现在可以直接尝试的动作:
- 是否需要等待开发者修复:

## 置信度
- 高 / 中 / 低
