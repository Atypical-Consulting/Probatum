// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CodeAnalysis.CSharp.Syntax;

// Overloads that keep the API that existed before the ContractClauses slot was added to these nodes. They let existing
// callers compile unchanged: Update preserves the clauses of the node, and the factories create a node without clauses.

namespace Microsoft.CodeAnalysis.CSharp.Syntax
{
    public partial class AccessorDeclarationSyntax
    {
        public AccessorDeclarationSyntax Update(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            SyntaxToken keyword,
            BlockSyntax? body,
            ArrowExpressionClauseSyntax? expressionBody,
            SyntaxToken semicolonToken)
            => Update(
                attributeLists: attributeLists,
                modifiers: modifiers,
                keyword: keyword,
                contractClauses: this.ContractClauses,
                body: body,
                expressionBody: expressionBody,
                semicolonToken: semicolonToken);
    }

    public partial class ConstructorDeclarationSyntax
    {
        public ConstructorDeclarationSyntax Update(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            SyntaxToken identifier,
            ParameterListSyntax parameterList,
            ConstructorInitializerSyntax? initializer,
            BlockSyntax? body,
            ArrowExpressionClauseSyntax? expressionBody,
            SyntaxToken semicolonToken)
            => Update(
                attributeLists: attributeLists,
                modifiers: modifiers,
                identifier: identifier,
                parameterList: parameterList,
                initializer: initializer,
                contractClauses: this.ContractClauses,
                body: body,
                expressionBody: expressionBody,
                semicolonToken: semicolonToken);
    }

    public partial class ForEachStatementSyntax
    {
        public ForEachStatementSyntax Update(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxToken awaitKeyword,
            SyntaxToken forEachKeyword,
            SyntaxToken openParenToken,
            TypeSyntax type,
            SyntaxToken identifier,
            SyntaxToken inKeyword,
            ExpressionSyntax expression,
            SyntaxToken closeParenToken,
            StatementSyntax statement)
            => Update(
                attributeLists: attributeLists,
                awaitKeyword: awaitKeyword,
                forEachKeyword: forEachKeyword,
                openParenToken: openParenToken,
                type: type,
                identifier: identifier,
                inKeyword: inKeyword,
                expression: expression,
                closeParenToken: closeParenToken,
                contractClauses: this.ContractClauses,
                statement: statement);
    }

    public partial class ForStatementSyntax
    {
        public ForStatementSyntax Update(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxToken forKeyword,
            SyntaxToken openParenToken,
            VariableDeclarationSyntax? declaration,
            SeparatedSyntaxList<ExpressionSyntax> initializers,
            SyntaxToken firstSemicolonToken,
            ExpressionSyntax? condition,
            SyntaxToken secondSemicolonToken,
            SeparatedSyntaxList<ExpressionSyntax> incrementors,
            SyntaxToken closeParenToken,
            StatementSyntax statement)
            => Update(
                attributeLists: attributeLists,
                forKeyword: forKeyword,
                openParenToken: openParenToken,
                declaration: declaration,
                initializers: initializers,
                firstSemicolonToken: firstSemicolonToken,
                condition: condition,
                secondSemicolonToken: secondSemicolonToken,
                incrementors: incrementors,
                closeParenToken: closeParenToken,
                contractClauses: this.ContractClauses,
                statement: statement);
    }

    public partial class IndexerDeclarationSyntax
    {
        public IndexerDeclarationSyntax Update(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            TypeSyntax type,
            ExplicitInterfaceSpecifierSyntax? explicitInterfaceSpecifier,
            SyntaxToken thisKeyword,
            BracketedParameterListSyntax parameterList,
            AccessorListSyntax? accessorList,
            ArrowExpressionClauseSyntax? expressionBody,
            SyntaxToken semicolonToken)
            => Update(
                attributeLists: attributeLists,
                modifiers: modifiers,
                type: type,
                explicitInterfaceSpecifier: explicitInterfaceSpecifier,
                thisKeyword: thisKeyword,
                parameterList: parameterList,
                contractClauses: this.ContractClauses,
                accessorList: accessorList,
                expressionBody: expressionBody,
                semicolonToken: semicolonToken);
    }

    public partial class MethodDeclarationSyntax
    {
        public MethodDeclarationSyntax Update(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            TypeSyntax returnType,
            ExplicitInterfaceSpecifierSyntax? explicitInterfaceSpecifier,
            SyntaxToken identifier,
            TypeParameterListSyntax? typeParameterList,
            ParameterListSyntax parameterList,
            SyntaxList<TypeParameterConstraintClauseSyntax> constraintClauses,
            BlockSyntax? body,
            ArrowExpressionClauseSyntax? expressionBody,
            SyntaxToken semicolonToken)
            => Update(
                attributeLists: attributeLists,
                modifiers: modifiers,
                returnType: returnType,
                explicitInterfaceSpecifier: explicitInterfaceSpecifier,
                identifier: identifier,
                typeParameterList: typeParameterList,
                parameterList: parameterList,
                constraintClauses: constraintClauses,
                contractClauses: this.ContractClauses,
                body: body,
                expressionBody: expressionBody,
                semicolonToken: semicolonToken);
    }

    public partial class PropertyDeclarationSyntax
    {
        public PropertyDeclarationSyntax Update(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            TypeSyntax type,
            ExplicitInterfaceSpecifierSyntax? explicitInterfaceSpecifier,
            SyntaxToken identifier,
            AccessorListSyntax? accessorList,
            ArrowExpressionClauseSyntax? expressionBody,
            EqualsValueClauseSyntax? initializer,
            SyntaxToken semicolonToken)
            => Update(
                attributeLists: attributeLists,
                modifiers: modifiers,
                type: type,
                explicitInterfaceSpecifier: explicitInterfaceSpecifier,
                identifier: identifier,
                contractClauses: this.ContractClauses,
                accessorList: accessorList,
                expressionBody: expressionBody,
                initializer: initializer,
                semicolonToken: semicolonToken);
    }

    public partial class WhileStatementSyntax
    {
        public WhileStatementSyntax Update(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxToken whileKeyword,
            SyntaxToken openParenToken,
            ExpressionSyntax condition,
            SyntaxToken closeParenToken,
            StatementSyntax statement)
            => Update(
                attributeLists: attributeLists,
                whileKeyword: whileKeyword,
                openParenToken: openParenToken,
                condition: condition,
                closeParenToken: closeParenToken,
                contractClauses: this.ContractClauses,
                statement: statement);
    }
}

namespace Microsoft.CodeAnalysis.CSharp
{
    public static partial class SyntaxFactory
    {
        public static AccessorDeclarationSyntax AccessorDeclaration(
            SyntaxKind kind)
            => AccessorDeclaration(
                kind: kind,
                contractClauses: default);

        public static AccessorDeclarationSyntax AccessorDeclaration(
            SyntaxKind kind,
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            BlockSyntax? body,
            ArrowExpressionClauseSyntax? expressionBody)
            => AccessorDeclaration(
                kind: kind,
                attributeLists: attributeLists,
                modifiers: modifiers,
                contractClauses: default,
                body: body,
                expressionBody: expressionBody);

        public static AccessorDeclarationSyntax AccessorDeclaration(
            SyntaxKind kind,
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            SyntaxToken keyword,
            BlockSyntax? body,
            ArrowExpressionClauseSyntax? expressionBody,
            SyntaxToken semicolonToken)
            => AccessorDeclaration(
                kind: kind,
                attributeLists: attributeLists,
                modifiers: modifiers,
                keyword: keyword,
                contractClauses: default,
                body: body,
                expressionBody: expressionBody,
                semicolonToken: semicolonToken);

        public static ConstructorDeclarationSyntax ConstructorDeclaration(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            SyntaxToken identifier,
            ParameterListSyntax parameterList,
            ConstructorInitializerSyntax? initializer,
            BlockSyntax? body,
            ArrowExpressionClauseSyntax? expressionBody)
            => ConstructorDeclaration(
                attributeLists: attributeLists,
                modifiers: modifiers,
                identifier: identifier,
                parameterList: parameterList,
                initializer: initializer,
                contractClauses: default,
                body: body,
                expressionBody: expressionBody);

        public static ConstructorDeclarationSyntax ConstructorDeclaration(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            SyntaxToken identifier,
            ParameterListSyntax parameterList,
            ConstructorInitializerSyntax? initializer,
            BlockSyntax? body,
            ArrowExpressionClauseSyntax? expressionBody,
            SyntaxToken semicolonToken)
            => ConstructorDeclaration(
                attributeLists: attributeLists,
                modifiers: modifiers,
                identifier: identifier,
                parameterList: parameterList,
                initializer: initializer,
                contractClauses: default,
                body: body,
                expressionBody: expressionBody,
                semicolonToken: semicolonToken);

        public static ForEachStatementSyntax ForEachStatement(
            SyntaxList<AttributeListSyntax> attributeLists,
            TypeSyntax type,
            SyntaxToken identifier,
            ExpressionSyntax expression,
            StatementSyntax statement)
            => ForEachStatement(
                attributeLists: attributeLists,
                type: type,
                identifier: identifier,
                expression: expression,
                contractClauses: default,
                statement: statement);

        public static ForEachStatementSyntax ForEachStatement(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxToken awaitKeyword,
            SyntaxToken forEachKeyword,
            SyntaxToken openParenToken,
            TypeSyntax type,
            SyntaxToken identifier,
            SyntaxToken inKeyword,
            ExpressionSyntax expression,
            SyntaxToken closeParenToken,
            StatementSyntax statement)
            => ForEachStatement(
                attributeLists: attributeLists,
                awaitKeyword: awaitKeyword,
                forEachKeyword: forEachKeyword,
                openParenToken: openParenToken,
                type: type,
                identifier: identifier,
                inKeyword: inKeyword,
                expression: expression,
                closeParenToken: closeParenToken,
                contractClauses: default,
                statement: statement);

        public static ForStatementSyntax ForStatement(
            SyntaxList<AttributeListSyntax> attributeLists,
            VariableDeclarationSyntax? declaration,
            SeparatedSyntaxList<ExpressionSyntax> initializers,
            ExpressionSyntax? condition,
            SeparatedSyntaxList<ExpressionSyntax> incrementors,
            StatementSyntax statement)
            => ForStatement(
                attributeLists: attributeLists,
                declaration: declaration,
                initializers: initializers,
                condition: condition,
                incrementors: incrementors,
                contractClauses: default,
                statement: statement);

        public static ForStatementSyntax ForStatement(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxToken forKeyword,
            SyntaxToken openParenToken,
            VariableDeclarationSyntax? declaration,
            SeparatedSyntaxList<ExpressionSyntax> initializers,
            SyntaxToken firstSemicolonToken,
            ExpressionSyntax? condition,
            SyntaxToken secondSemicolonToken,
            SeparatedSyntaxList<ExpressionSyntax> incrementors,
            SyntaxToken closeParenToken,
            StatementSyntax statement)
            => ForStatement(
                attributeLists: attributeLists,
                forKeyword: forKeyword,
                openParenToken: openParenToken,
                declaration: declaration,
                initializers: initializers,
                firstSemicolonToken: firstSemicolonToken,
                condition: condition,
                secondSemicolonToken: secondSemicolonToken,
                incrementors: incrementors,
                closeParenToken: closeParenToken,
                contractClauses: default,
                statement: statement);

        public static IndexerDeclarationSyntax IndexerDeclaration(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            TypeSyntax type,
            ExplicitInterfaceSpecifierSyntax? explicitInterfaceSpecifier,
            BracketedParameterListSyntax parameterList,
            AccessorListSyntax? accessorList,
            ArrowExpressionClauseSyntax? expressionBody)
            => IndexerDeclaration(
                attributeLists: attributeLists,
                modifiers: modifiers,
                type: type,
                explicitInterfaceSpecifier: explicitInterfaceSpecifier,
                parameterList: parameterList,
                contractClauses: default,
                accessorList: accessorList,
                expressionBody: expressionBody);

        public static IndexerDeclarationSyntax IndexerDeclaration(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            TypeSyntax type,
            ExplicitInterfaceSpecifierSyntax? explicitInterfaceSpecifier,
            SyntaxToken thisKeyword,
            BracketedParameterListSyntax parameterList,
            AccessorListSyntax? accessorList,
            ArrowExpressionClauseSyntax? expressionBody,
            SyntaxToken semicolonToken)
            => IndexerDeclaration(
                attributeLists: attributeLists,
                modifiers: modifiers,
                type: type,
                explicitInterfaceSpecifier: explicitInterfaceSpecifier,
                thisKeyword: thisKeyword,
                parameterList: parameterList,
                contractClauses: default,
                accessorList: accessorList,
                expressionBody: expressionBody,
                semicolonToken: semicolonToken);

        public static MethodDeclarationSyntax MethodDeclaration(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            TypeSyntax returnType,
            ExplicitInterfaceSpecifierSyntax? explicitInterfaceSpecifier,
            SyntaxToken identifier,
            TypeParameterListSyntax? typeParameterList,
            ParameterListSyntax parameterList,
            SyntaxList<TypeParameterConstraintClauseSyntax> constraintClauses,
            BlockSyntax? body,
            ArrowExpressionClauseSyntax? expressionBody)
            => MethodDeclaration(
                attributeLists: attributeLists,
                modifiers: modifiers,
                returnType: returnType,
                explicitInterfaceSpecifier: explicitInterfaceSpecifier,
                identifier: identifier,
                typeParameterList: typeParameterList,
                parameterList: parameterList,
                constraintClauses: constraintClauses,
                contractClauses: default,
                body: body,
                expressionBody: expressionBody);

        public static MethodDeclarationSyntax MethodDeclaration(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            TypeSyntax returnType,
            ExplicitInterfaceSpecifierSyntax? explicitInterfaceSpecifier,
            SyntaxToken identifier,
            TypeParameterListSyntax? typeParameterList,
            ParameterListSyntax parameterList,
            SyntaxList<TypeParameterConstraintClauseSyntax> constraintClauses,
            BlockSyntax? body,
            ArrowExpressionClauseSyntax? expressionBody,
            SyntaxToken semicolonToken)
            => MethodDeclaration(
                attributeLists: attributeLists,
                modifiers: modifiers,
                returnType: returnType,
                explicitInterfaceSpecifier: explicitInterfaceSpecifier,
                identifier: identifier,
                typeParameterList: typeParameterList,
                parameterList: parameterList,
                constraintClauses: constraintClauses,
                contractClauses: default,
                body: body,
                expressionBody: expressionBody,
                semicolonToken: semicolonToken);

        public static PropertyDeclarationSyntax PropertyDeclaration(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            TypeSyntax type,
            ExplicitInterfaceSpecifierSyntax? explicitInterfaceSpecifier,
            SyntaxToken identifier,
            AccessorListSyntax? accessorList,
            ArrowExpressionClauseSyntax? expressionBody,
            EqualsValueClauseSyntax? initializer)
            => PropertyDeclaration(
                attributeLists: attributeLists,
                modifiers: modifiers,
                type: type,
                explicitInterfaceSpecifier: explicitInterfaceSpecifier,
                identifier: identifier,
                contractClauses: default,
                accessorList: accessorList,
                expressionBody: expressionBody,
                initializer: initializer);

        public static PropertyDeclarationSyntax PropertyDeclaration(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxTokenList modifiers,
            TypeSyntax type,
            ExplicitInterfaceSpecifierSyntax? explicitInterfaceSpecifier,
            SyntaxToken identifier,
            AccessorListSyntax? accessorList,
            ArrowExpressionClauseSyntax? expressionBody,
            EqualsValueClauseSyntax? initializer,
            SyntaxToken semicolonToken)
            => PropertyDeclaration(
                attributeLists: attributeLists,
                modifiers: modifiers,
                type: type,
                explicitInterfaceSpecifier: explicitInterfaceSpecifier,
                identifier: identifier,
                contractClauses: default,
                accessorList: accessorList,
                expressionBody: expressionBody,
                initializer: initializer,
                semicolonToken: semicolonToken);

        public static WhileStatementSyntax WhileStatement(
            SyntaxList<AttributeListSyntax> attributeLists,
            ExpressionSyntax condition,
            StatementSyntax statement)
            => WhileStatement(
                attributeLists: attributeLists,
                condition: condition,
                contractClauses: default,
                statement: statement);

        public static WhileStatementSyntax WhileStatement(
            SyntaxList<AttributeListSyntax> attributeLists,
            SyntaxToken whileKeyword,
            SyntaxToken openParenToken,
            ExpressionSyntax condition,
            SyntaxToken closeParenToken,
            StatementSyntax statement)
            => WhileStatement(
                attributeLists: attributeLists,
                whileKeyword: whileKeyword,
                openParenToken: openParenToken,
                condition: condition,
                closeParenToken: closeParenToken,
                contractClauses: default,
                statement: statement);
    }
}
