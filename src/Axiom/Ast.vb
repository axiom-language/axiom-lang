Option Strict On
Option Explicit On
Option Infer On

Imports System
Imports System.Collections.Generic
Imports System.Numerics

Namespace Syntax

    Public MustInherit Class AstNode
        Public ReadOnly Property Span As SourceSpan

        Protected Sub New(span As SourceSpan)
            Me.Span = span
        End Sub
    End Class

    Public NotInheritable Class ProgramNode
        Inherits AstNode

        Public ReadOnly Property Forms As List(Of AstNode)

        Public Sub New(forms As List(Of AstNode), span As SourceSpan)
            MyBase.New(span)
            Me.Forms = forms
        End Sub
    End Class

    ' ---------------------------------------------------------------------
    ' Top-level definitions
    ' ---------------------------------------------------------------------

    Public MustInherit Class DefinitionNode
        Inherits AstNode

        Protected Sub New(span As SourceSpan)
            MyBase.New(span)
        End Sub
    End Class

    Public NotInheritable Class ParameterNode
        Inherits AstNode

        Public ReadOnly Property Name As String
        Public ReadOnly Property TypeAnnotation As TypeNode

        Public Sub New(name As String, typeNode As TypeNode, span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.TypeAnnotation = typeNode
        End Sub
    End Class

    Public NotInheritable Class BindingNode
        Inherits AstNode

        Public ReadOnly Property Name As String
        Public ReadOnly Property TypeAnnotation As TypeNode
        Public ReadOnly Property Value As ExprNode

        Public Sub New(name As String, typeNode As TypeNode, value As ExprNode, span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.TypeAnnotation = typeNode
            Me.Value = value
        End Sub
    End Class

    Public NotInheritable Class DefnDeclaration
        Inherits DefinitionNode

        Public ReadOnly Property Name As String
        Public ReadOnly Property Parameters As List(Of ParameterNode)
        Public ReadOnly Property ReturnType As TypeNode
        Public ReadOnly Property Body As List(Of ExprNode)

        Public Sub New(name As String, parameters As List(Of ParameterNode), returnType As TypeNode, body As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.Parameters = parameters
            Me.ReturnType = returnType
            Me.Body = body
        End Sub
    End Class

    Public NotInheritable Class DefDeclaration
        Inherits DefinitionNode

        Public ReadOnly Property Name As String
        Public ReadOnly Property TypeAnnotation As TypeNode
        Public ReadOnly Property Value As ExprNode

        Public Sub New(name As String, typeNode As TypeNode, value As ExprNode, span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.TypeAnnotation = typeNode
            Me.Value = value
        End Sub
    End Class

    Public NotInheritable Class FieldDeclaration
        Inherits AstNode

        ''' <summary>Nothing for an anonymous (positional) field.</summary>
        Public ReadOnly Property Name As String
        Public ReadOnly Property TypeAnnotation As TypeNode

        Public Sub New(name As String, typeNode As TypeNode, span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.TypeAnnotation = typeNode
        End Sub
    End Class

    Public NotInheritable Class ConstructorDeclaration
        Inherits AstNode

        Public ReadOnly Property Name As String
        Public ReadOnly Property Fields As List(Of FieldDeclaration)

        Public Sub New(name As String, fields As List(Of FieldDeclaration), span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.Fields = fields
        End Sub
    End Class

    Public NotInheritable Class DataDeclaration
        Inherits DefinitionNode

        Public ReadOnly Property Name As String
        Public ReadOnly Property TypeParameters As List(Of String)
        Public ReadOnly Property Constructors As List(Of ConstructorDeclaration)

        Public Sub New(name As String, typeParameters As List(Of String), constructors As List(Of ConstructorDeclaration), span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.TypeParameters = typeParameters
            Me.Constructors = constructors
        End Sub
    End Class

    Public NotInheritable Class UseDeclaration
        Inherits DefinitionNode

        Public ReadOnly Property ModuleName As String
        Public ReadOnly Property ImportAll As Boolean
        Public ReadOnly Property Names As List(Of String)

        Public Sub New(moduleName As String, importAll As Boolean, names As List(Of String), span As SourceSpan)
            MyBase.New(span)
            Me.ModuleName = moduleName
            Me.ImportAll = importAll
            Me.Names = names
        End Sub
    End Class

    Public NotInheritable Class ModuleDeclaration
        Inherits DefinitionNode

        Public ReadOnly Property Name As String
        Public ReadOnly Property Forms As List(Of AstNode)

        Public Sub New(name As String, forms As List(Of AstNode), span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.Forms = forms
        End Sub
    End Class

    ' ---------------------------------------------------------------------
    ' Types
    ' ---------------------------------------------------------------------

    Public MustInherit Class TypeNode
        Inherits AstNode

        Protected Sub New(span As SourceSpan)
            MyBase.New(span)
        End Sub
    End Class

    Public NotInheritable Class NamedTypeNode
        Inherits TypeNode

        Public ReadOnly Property Name As String
        Public ReadOnly Property IsTypeVariable As Boolean

        Public Sub New(name As String, isTypeVariable As Boolean, span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.IsTypeVariable = isTypeVariable
        End Sub
    End Class

    Public NotInheritable Class UnitTypeNode
        Inherits TypeNode

        Public Sub New(span As SourceSpan)
            MyBase.New(span)
        End Sub
    End Class

    Public NotInheritable Class TupleTypeNode
        Inherits TypeNode

        Public ReadOnly Property Elements As List(Of TypeNode)

        Public Sub New(elements As List(Of TypeNode), span As SourceSpan)
            MyBase.New(span)
            Me.Elements = elements
        End Sub
    End Class

    Public NotInheritable Class FunctionTypeNode
        Inherits TypeNode

        Public ReadOnly Property ParameterTypes As List(Of TypeNode)
        Public ReadOnly Property ReturnType As TypeNode

        Public Sub New(parameterTypes As List(Of TypeNode), returnType As TypeNode, span As SourceSpan)
            MyBase.New(span)
            Me.ParameterTypes = parameterTypes
            Me.ReturnType = returnType
        End Sub
    End Class

    Public NotInheritable Class TypeApplicationNode
        Inherits TypeNode

        Public ReadOnly Property Name As String
        Public ReadOnly Property Arguments As List(Of TypeNode)

        Public Sub New(name As String, arguments As List(Of TypeNode), span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.Arguments = arguments
        End Sub
    End Class

    Public NotInheritable Class ErrorTypeNode
        Inherits TypeNode

        Public ReadOnly Property Reason As String

        Public Sub New(reason As String, span As SourceSpan)
            MyBase.New(span)
            Me.Reason = reason
        End Sub
    End Class

    ' ---------------------------------------------------------------------
    ' Patterns
    ' ---------------------------------------------------------------------

    Public MustInherit Class PatternNode
        Inherits AstNode

        Protected Sub New(span As SourceSpan)
            MyBase.New(span)
        End Sub
    End Class

    Public NotInheritable Class WildcardPatternNode
        Inherits PatternNode

        Public Sub New(span As SourceSpan)
            MyBase.New(span)
        End Sub
    End Class

    Public NotInheritable Class VariablePatternNode
        Inherits PatternNode

        Public ReadOnly Property Name As String

        Public Sub New(name As String, span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
        End Sub
    End Class

    Public NotInheritable Class LiteralPatternNode
        Inherits PatternNode

        Public ReadOnly Property Literal As LiteralExprNode

        Public Sub New(literal As LiteralExprNode, span As SourceSpan)
            MyBase.New(span)
            Me.Literal = literal
        End Sub
    End Class

    Public NotInheritable Class ConstructorPatternNode
        Inherits PatternNode

        Public ReadOnly Property Name As String
        Public ReadOnly Property Arguments As List(Of PatternNode)

        Public Sub New(name As String, arguments As List(Of PatternNode), span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.Arguments = arguments
        End Sub
    End Class

    Public NotInheritable Class TuplePatternNode
        Inherits PatternNode

        Public ReadOnly Property Elements As List(Of PatternNode)

        Public Sub New(elements As List(Of PatternNode), span As SourceSpan)
            MyBase.New(span)
            Me.Elements = elements
        End Sub
    End Class

    Public NotInheritable Class AsPatternNode
        Inherits PatternNode

        Public ReadOnly Property Name As String
        Public ReadOnly Property Pattern As PatternNode

        Public Sub New(name As String, pattern As PatternNode, span As SourceSpan)
            MyBase.New(span)
            Me.Name = name
            Me.Pattern = pattern
        End Sub
    End Class

    Public NotInheritable Class GuardPatternNode
        Inherits PatternNode

        Public ReadOnly Property Pattern As PatternNode
        Public ReadOnly Property Condition As ExprNode

        Public Sub New(pattern As PatternNode, condition As ExprNode, span As SourceSpan)
            MyBase.New(span)
            Me.Pattern = pattern
            Me.Condition = condition
        End Sub
    End Class

    Public NotInheritable Class ErrorPatternNode
        Inherits PatternNode

        Public ReadOnly Property Reason As String

        Public Sub New(reason As String, span As SourceSpan)
            MyBase.New(span)
            Me.Reason = reason
        End Sub
    End Class

    ' ---------------------------------------------------------------------
    ' Expressions
    ' ---------------------------------------------------------------------

    Public MustInherit Class ExprNode
        Inherits AstNode

        Protected Sub New(span As SourceSpan)
            MyBase.New(span)
        End Sub
    End Class

    Public Enum IdentifierKind
        ValueIdentifier
        TypeOrConstructor
        Symbolic
        FieldAccessor
        Qualified
    End Enum

    Public NotInheritable Class ErrorExprNode
        Inherits ExprNode

        Public ReadOnly Property Reason As String

        Public Sub New(reason As String, span As SourceSpan)
            MyBase.New(span)
            Me.Reason = reason
        End Sub
    End Class

    Public NotInheritable Class NameExprNode
        Inherits ExprNode

        Public ReadOnly Property Text As String
        Public ReadOnly Property Kind As IdentifierKind
        Public ReadOnly Property ModuleName As String
        Public ReadOnly Property MemberName As String

        Public Sub New(text As String, kind As IdentifierKind, moduleName As String, memberName As String, span As SourceSpan)
            MyBase.New(span)
            Me.Text = text
            Me.Kind = kind
            Me.ModuleName = moduleName
            Me.MemberName = memberName
        End Sub
    End Class

    Public MustInherit Class LiteralExprNode
        Inherits ExprNode

        Public ReadOnly Property RawText As String

        Protected Sub New(rawText As String, span As SourceSpan)
            MyBase.New(span)
            Me.RawText = rawText
        End Sub
    End Class

    Public NotInheritable Class IntegerLiteralExprNode
        Inherits LiteralExprNode

        Public ReadOnly Property Value As BigInteger
        Public ReadOnly Property Suffix As String

        Public Sub New(value As BigInteger, suffix As String, rawText As String, span As SourceSpan)
            MyBase.New(rawText, span)
            Me.Value = value
            Me.Suffix = If(suffix, String.Empty)
        End Sub
    End Class

    Public NotInheritable Class DecimalLiteralExprNode
        Inherits LiteralExprNode

        Public ReadOnly Property Value As Double
        Public ReadOnly Property Suffix As String

        Public Sub New(value As Double, suffix As String, rawText As String, span As SourceSpan)
            MyBase.New(rawText, span)
            Me.Value = value
            Me.Suffix = If(suffix, String.Empty)
        End Sub
    End Class

    Public NotInheritable Class StringLiteralExprNode
        Inherits LiteralExprNode

        Public ReadOnly Property Value As String

        Public Sub New(value As String, rawText As String, span As SourceSpan)
            MyBase.New(rawText, span)
            Me.Value = value
        End Sub
    End Class

    Public NotInheritable Class CharLiteralExprNode
        Inherits LiteralExprNode

        Public ReadOnly Property Value As String
        Public ReadOnly Property CodePoint As Integer

        Public Sub New(value As String, codePoint As Integer, rawText As String, span As SourceSpan)
            MyBase.New(rawText, span)
            Me.Value = value
            Me.CodePoint = codePoint
        End Sub
    End Class

    Public NotInheritable Class BoolLiteralExprNode
        Inherits LiteralExprNode

        Public ReadOnly Property Value As Boolean

        Public Sub New(value As Boolean, rawText As String, span As SourceSpan)
            MyBase.New(rawText, span)
            Me.Value = value
        End Sub
    End Class

    Public NotInheritable Class UnitLiteralExprNode
        Inherits LiteralExprNode

        Public Sub New(rawText As String, span As SourceSpan)
            MyBase.New(rawText, span)
        End Sub
    End Class

    Public NotInheritable Class CallExprNode
        Inherits ExprNode

        Public ReadOnly Property Callee As ExprNode
        Public ReadOnly Property Arguments As List(Of ExprNode)

        Public Sub New(callee As ExprNode, arguments As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Callee = callee
            Me.Arguments = arguments
        End Sub
    End Class

    Public NotInheritable Class AtExprNode
        Inherits ExprNode

        ''' <summary>All arguments inside (at ...). One argument reads a Ref; two or more read indexed/chained places.</summary>
        Public ReadOnly Property Arguments As List(Of ExprNode)

        Public Sub New(arguments As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Arguments = arguments
        End Sub
    End Class

    Public NotInheritable Class IfExprNode
        Inherits ExprNode

        Public ReadOnly Property Condition As ExprNode
        Public ReadOnly Property ThenBranch As ExprNode
        Public ReadOnly Property ElseBranch As ExprNode

        Public Sub New(condition As ExprNode, thenBranch As ExprNode, elseBranch As ExprNode, span As SourceSpan)
            MyBase.New(span)
            Me.Condition = condition
            Me.ThenBranch = thenBranch
            Me.ElseBranch = elseBranch
        End Sub
    End Class

    Public NotInheritable Class WhenExprNode
        Inherits ExprNode

        Public ReadOnly Property Condition As ExprNode
        Public ReadOnly Property Body As List(Of ExprNode)

        Public Sub New(condition As ExprNode, body As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Condition = condition
            Me.Body = body
        End Sub
    End Class

    Public NotInheritable Class LetExprNode
        Inherits ExprNode

        Public ReadOnly Property Bindings As List(Of BindingNode)
        Public ReadOnly Property Body As List(Of ExprNode)

        Public Sub New(bindings As List(Of BindingNode), body As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Bindings = bindings
            Me.Body = body
        End Sub
    End Class

    Public NotInheritable Class FnExprNode
        Inherits ExprNode

        Public ReadOnly Property Parameters As List(Of ParameterNode)
        ''' <summary>Nothing when the return type is not annotated.</summary>
        Public ReadOnly Property ReturnType As TypeNode
        Public ReadOnly Property Body As List(Of ExprNode)

        Public Sub New(parameters As List(Of ParameterNode), returnType As TypeNode, body As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Parameters = parameters
            Me.ReturnType = returnType
            Me.Body = body
        End Sub
    End Class

    Public NotInheritable Class LoopExprNode
        Inherits ExprNode

        Public ReadOnly Property Bindings As List(Of BindingNode)
        Public ReadOnly Property Body As List(Of ExprNode)

        Public Sub New(bindings As List(Of BindingNode), body As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Bindings = bindings
            Me.Body = body
        End Sub
    End Class

    Public NotInheritable Class RecurExprNode
        Inherits ExprNode

        Public ReadOnly Property Arguments As List(Of ExprNode)

        Public Sub New(arguments As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Arguments = arguments
        End Sub
    End Class

    Public NotInheritable Class ForExprNode
        Inherits ExprNode

        Public ReadOnly Property Pattern As PatternNode
        Public ReadOnly Property Collection As ExprNode
        Public ReadOnly Property Body As List(Of ExprNode)

        Public Sub New(pattern As PatternNode, collection As ExprNode, body As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Pattern = pattern
            Me.Collection = collection
            Me.Body = body
        End Sub
    End Class

    Public NotInheritable Class ForCollectExprNode
        Inherits ExprNode

        Public ReadOnly Property Pattern As PatternNode
        Public ReadOnly Property Collection As ExprNode
        Public ReadOnly Property Body As ExprNode

        Public Sub New(pattern As PatternNode, collection As ExprNode, body As ExprNode, span As SourceSpan)
            MyBase.New(span)
            Me.Pattern = pattern
            Me.Collection = collection
            Me.Body = body
        End Sub
    End Class

    Public NotInheritable Class WhileExprNode
        Inherits ExprNode

        Public ReadOnly Property Condition As ExprNode
        Public ReadOnly Property Body As List(Of ExprNode)

        Public Sub New(condition As ExprNode, body As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Condition = condition
            Me.Body = body
        End Sub
    End Class

    Public NotInheritable Class MatchClauseNode
        Inherits AstNode

        Public ReadOnly Property Pattern As PatternNode
        Public ReadOnly Property Body As List(Of ExprNode)

        Public Sub New(pattern As PatternNode, body As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Pattern = pattern
            Me.Body = body
        End Sub
    End Class

    Public NotInheritable Class MatchExprNode
        Inherits ExprNode

        Public ReadOnly Property Scrutinee As ExprNode
        Public ReadOnly Property Clauses As List(Of MatchClauseNode)

        Public Sub New(scrutinee As ExprNode, clauses As List(Of MatchClauseNode), span As SourceSpan)
            MyBase.New(span)
            Me.Scrutinee = scrutinee
            Me.Clauses = clauses
        End Sub
    End Class

    Public NotInheritable Class CondClauseNode
        Inherits AstNode

        Public ReadOnly Property Condition As ExprNode
        Public ReadOnly Property Result As ExprNode

        Public Sub New(condition As ExprNode, result As ExprNode, span As SourceSpan)
            MyBase.New(span)
            Me.Condition = condition
            Me.Result = result
        End Sub
    End Class

    Public NotInheritable Class CondExprNode
        Inherits ExprNode

        Public ReadOnly Property Clauses As List(Of CondClauseNode)
        Public ReadOnly Property ElseBody As ExprNode

        Public Sub New(clauses As List(Of CondClauseNode), elseBody As ExprNode, span As SourceSpan)
            MyBase.New(span)
            Me.Clauses = clauses
            Me.ElseBody = elseBody
        End Sub
    End Class

    Public Enum LogicalOperatorKind
        LogicalAnd
        LogicalOr
    End Enum

    Public NotInheritable Class LogicalExprNode
        Inherits ExprNode

        Public ReadOnly Property LogicalOperator As LogicalOperatorKind
        Public ReadOnly Property Operands As List(Of ExprNode)

        Public Sub New(op As LogicalOperatorKind, operands As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.LogicalOperator = op
            Me.Operands = operands
        End Sub
    End Class

    Public MustInherit Class PlaceNode
        Inherits AstNode

        Protected Sub New(span As SourceSpan)
            MyBase.New(span)
        End Sub
    End Class

    Public NotInheritable Class AtPlaceNode
        Inherits PlaceNode

        Public ReadOnly Property Arguments As List(Of ExprNode)

        Public Sub New(arguments As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Arguments = arguments
        End Sub
    End Class

    Public NotInheritable Class SetExprNode
        Inherits ExprNode

        Public ReadOnly Property Target As PlaceNode
        Public ReadOnly Property Value As ExprNode

        Public Sub New(target As PlaceNode, value As ExprNode, span As SourceSpan)
            MyBase.New(span)
            Me.Target = target
            Me.Value = value
        End Sub
    End Class

    Public NotInheritable Class VecLiteralExprNode
        Inherits ExprNode

        Public ReadOnly Property Items As List(Of ExprNode)

        Public Sub New(items As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Items = items
        End Sub
    End Class

    Public NotInheritable Class MapEntryNode
        Inherits AstNode

        Public ReadOnly Property Key As ExprNode
        Public ReadOnly Property Value As ExprNode

        Public Sub New(key As ExprNode, value As ExprNode, span As SourceSpan)
            MyBase.New(span)
            Me.Key = key
            Me.Value = value
        End Sub
    End Class

    Public NotInheritable Class MapLiteralExprNode
        Inherits ExprNode

        Public ReadOnly Property Entries As List(Of MapEntryNode)

        Public Sub New(entries As List(Of MapEntryNode), span As SourceSpan)
            MyBase.New(span)
            Me.Entries = entries
        End Sub
    End Class

    Public NotInheritable Class SetLiteralExprNode
        Inherits ExprNode

        Public ReadOnly Property Items As List(Of ExprNode)

        Public Sub New(items As List(Of ExprNode), span As SourceSpan)
            MyBase.New(span)
            Me.Items = items
        End Sub
    End Class

End Namespace
